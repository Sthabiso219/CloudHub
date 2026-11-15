using System;
using System.Data;
using System.Diagnostics;
using System.Data.Entity;
using System.Data.SqlClient;
using System.Linq;
using System.Threading.Tasks;
using CloudHub.Models;

namespace CloudHub.Services
{
    // Handles payment verification and atomic subscription activation.
    public sealed class PaystackPaymentProcessor
    {
        public async Task<ServiceResult> ConfirmAsync(string reference)
        {
            if (String.IsNullOrWhiteSpace(reference) || reference.Length > 100)
                return ServiceResult.Fail("Invalid reference.");

            // The gateway request must happen outside the SQL transaction.
            using (var lookup = new CloudHubDbContext())
            {
                var attempt = await lookup.PaymentTransactions.AsNoTracking()
                    .Include(p => p.Invoice)
                    .FirstOrDefaultAsync(p => p.Reference == reference);
                if (attempt == null || attempt.Invoice == null || attempt.Provider != "Paystack")
                    return ServiceResult.Fail("Payment not found.");

                var verified = await new PaystackVerificationService()
                    .VerifyAsync(attempt, attempt.Invoice);
                if (!verified.Succeeded)
                {
                    Trace.TraceWarning("Paystack verification rejected reference " + reference + ": " + verified.Message);
                    return ServiceResult.Fail("Payment is not confirmed by Paystack: " + verified.Message);
                }

                using (var db = new CloudHubDbContext())
                using (var tx = db.Database.BeginTransaction(IsolationLevel.Serializable))
                {
                    // Serializes concurrent confirmations for this invoice. All other
                    // invoice mutations must use the same lock for full protection.
                    var lockResult = await db.Database.SqlQuery<int>(
                        "DECLARE @result int; EXEC @result = sp_getapplock " +
                        "@Resource=@resource, @LockMode='Exclusive', " +
                        "@LockOwner='Transaction', @LockTimeout=15000; SELECT @result;",
                        new SqlParameter("@resource", "CloudHubInvoice:" + attempt.InvoiceId))
                        .SingleAsync();
                    if (lockResult < 0)
                        return ServiceResult.Fail("Payment is being processed. Try again shortly.");

                    var payment = await db.PaymentTransactions
                        .Include(p => p.Invoice)
                        .FirstOrDefaultAsync(p => p.Reference == reference);
                    if (payment == null || payment.Invoice == null)
                        return ServiceResult.Fail("Payment record disappeared.");
                    var invoice = payment.Invoice;

                    if (payment.InvoiceId != attempt.InvoiceId ||
                        payment.CustomerId != attempt.CustomerId ||
                        payment.CustomerId != invoice.CustomerId ||
                        payment.Provider != "Paystack" ||
                        payment.Amount != attempt.Amount ||
                        payment.Currency != attempt.Currency ||
                        invoice.Amount != attempt.Invoice.Amount ||
                        invoice.Currency != attempt.Invoice.Currency)
                        return ServiceResult.Fail("Payment details changed; manual review required.");

                    // Only the original successful transaction may be treated as
                    // an idempotent success for an already-paid invoice.
                    bool previouslyRecorded = payment.Status == PaymentTransactionStatus.Successful
                        && payment.PaidAt.HasValue;
                    if (invoice.Status == InvoiceStatus.Paid && !previouslyRecorded)
                    {
                        Trace.TraceError("Paid invoice " + invoice.InvoiceId +
                            " has a different successful gateway reference: " + reference);
                        return ServiceResult.Fail("Payment requires reconciliation; invoice already paid.");
                    }

                    // Record verified receipt even if the subscription was cancelled.
                    var now = DateTime.UtcNow;
                    payment.Status = PaymentTransactionStatus.Successful;
                    payment.VerifiedAt = now;
                    if (!payment.PaidAt.HasValue) payment.PaidAt = now;
                    payment.GatewayTransactionId = verified.GatewayTransactionId;
                    payment.PaymentMethod = verified.PaymentMethod;
                    payment.GatewayResponse = "Verified by Paystack";

                    if (invoice.Status == InvoiceStatus.Paid)
                    {
                        await db.SaveChangesAsync();
                        tx.Commit();
                        return ServiceResult.Ok("Payment already processed.");
                    }

                    if (invoice.Status == InvoiceStatus.Void)
                    {
                        await db.SaveChangesAsync();
                        tx.Commit();
                        return ServiceResult.Fail(
                            "Payment received for a void invoice. Reconciliation or refund required.");
                    }

                    if (invoice.Status != InvoiceStatus.Unpaid)
                        return ServiceResult.Fail("Invoice requires manual review.");

                    // Persist the verified receipt inside the uncommitted transaction.
                    // Activation guard queries SQL, not EF in-memory changes.
                    await db.SaveChangesAsync();
                    var service = new SubscriptionService(db);
                    var activation = await service.ActivatePaidInvoiceAsync(invoice.InvoiceId);
                    if (!activation.Succeeded)
                    {
                        // Preserve verified receipt, but do not activate an invalid plan.
                        await db.SaveChangesAsync();
                        tx.Commit();
                        Trace.TraceError("Payment verified but activation failed for invoice " +
                            invoice.InvoiceId + ": " + activation.Message);
                        return ServiceResult.Fail(
                            "Payment received, but subscription activation needs manual review: " + activation.Message);
                    }

                    await db.SaveChangesAsync();
                    tx.Commit();
                    return ServiceResult.Ok("Payment confirmed; subscription activated.");
                }
            }
        }
    }
}
