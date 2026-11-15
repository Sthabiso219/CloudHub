
using System;
using System.Data;
using System.Data.Entity;
using System.Linq;
using System.Threading.Tasks;
using CloudHub.Models;

namespace CloudHub.Services
{
    public class PaymentConfirmationService
    {
        private readonly CloudHubDbContext db;
        private readonly PaystackVerificationService verifier;

        public PaymentConfirmationService(CloudHubDbContext db)
        {
            this.db = db;
            verifier = new PaystackVerificationService();
        }

        public async Task<ServiceResult> ConfirmAsync(string reference)
        {
            if (string.IsNullOrWhiteSpace(reference))
                return ServiceResult.Fail("Missing payment reference.");

            // First retrieve the payment for server-side verification.
            var payment = await db.PaymentTransactions
                .AsNoTracking()
                .Include(p => p.Invoice)
                .FirstOrDefaultAsync(p => p.Reference == reference);

            if (payment == null || payment.Invoice == null)
                return ServiceResult.Fail("Payment not found.");

            // Paystack API call occurs OUTSIDE the SQL transaction.
            PaystackVerificationResult verified =
                await verifier.VerifyAsync(payment, payment.Invoice);

            if (!verified.Succeeded)
                return ServiceResult.Fail(
                    "Paystack has not confirmed this payment.");

            // Use a fresh context to avoid stale tracked entities.
            using (var workDb = new CloudHubDbContext())
            using (var tx = workDb.Database.BeginTransaction(
                IsolationLevel.Serializable))
            {
                // Re-read records inside the transaction.
                var currentPayment = await workDb.PaymentTransactions
                    .Include(p => p.Invoice)
                    .FirstOrDefaultAsync(
                        p => p.Reference == reference);

                if (currentPayment == null ||
                    currentPayment.Invoice == null)
                {
                    return ServiceResult.Fail("Payment not found.");
                }

                var invoice = currentPayment.Invoice;

                if (currentPayment.Provider != "Paystack" ||
                    currentPayment.CustomerId != invoice.CustomerId ||
                    currentPayment.InvoiceId != invoice.InvoiceId ||
                    currentPayment.Amount != payment.Amount ||
                    currentPayment.Currency != payment.Currency ||
                    invoice.Amount != payment.Invoice.Amount ||
                    invoice.Currency != payment.Invoice.Currency)
                {
                    return ServiceResult.Fail(
                        "Payment details changed during verification.");
                }

                if (currentPayment.Status ==
                        PaymentTransactionStatus.Successful &&
                    invoice.Status == InvoiceStatus.Paid)
                {
                    tx.Commit();
                    return ServiceResult.Ok(
                        "Payment already processed.");
                }

                // Record verified payment even if the invoice
                // was subsequently cancelled or voided.
                DateTime now = DateTime.UtcNow;

                currentPayment.Status =
                    PaymentTransactionStatus.Successful;
                currentPayment.VerifiedAt = now;
                currentPayment.PaidAt = now;

                currentPayment.GatewayTransactionId =
                    verified.GatewayTransactionId;

                currentPayment.PaymentMethod =
                    verified.PaymentMethod;

                currentPayment.GatewayResponse =
                    "Verified by Paystack";

                if (invoice.Status == InvoiceStatus.Void)
                {
                    // The customer paid a cancelled invoice.
                    // Keep the money recorded for reconciliation.
                    await workDb.SaveChangesAsync();
                    tx.Commit();

                    return ServiceResult.Fail(
                        "Payment received for a cancelled invoice. " +
                        "Manual reconciliation is required.");
                }

                if (invoice.Status == InvoiceStatus.Paid)
                {
                    await workDb.SaveChangesAsync();
                    tx.Commit();

                    return ServiceResult.Ok(
                        "Payment already recorded.");
                }

                if (invoice.Status != InvoiceStatus.Unpaid)
                {
                    return ServiceResult.Fail(
                        "Invoice cannot be activated.");
                }

                var subscriptionService =
                    new SubscriptionService(workDb);

                // Existing method participates in the
                // transaction already opened above.
                ServiceResult activation =
                    await subscriptionService
                        .ActivatePaidInvoiceAsync(invoice.InvoiceId);

                if (!activation.Succeeded)
                {
                    // Do not commit partial subscription changes.
                    // This case requires reconciliation.
                    return ServiceResult.Fail(
                        "Payment verified, but subscription " +
                        "activation requires reconciliation.");
                }

                await workDb.SaveChangesAsync();
                tx.Commit();

                return ServiceResult.Ok(
                    "Payment confirmed and subscription activated.");
            }
        }
    }
}
