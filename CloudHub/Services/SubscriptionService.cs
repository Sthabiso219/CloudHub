using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Threading.Tasks;
using CloudHub.Models;

namespace CloudHub.Services
{
    public class ServiceResult
    {
        public bool Succeeded { get; set; }
        public string Message { get; set; }
        public string Data { get; set; }

        public static ServiceResult Ok(string message = null, string data = null)
        {
            return new ServiceResult { Succeeded = true, Message = message, Data = data };
        }

        public static ServiceResult Fail(string message)
        {
            return new ServiceResult { Succeeded = false, Message = message };
        }
    }

    // All subscription business rules live here, so controllers stay thin.
    public class SubscriptionService
    {
        private const string Currency = "ZAR";
        private readonly CloudHubDbContext db;

        public SubscriptionService(CloudHubDbContext db)
        {
            this.db = db;
        }

        // ---------------------------------------------------------------
        // Reading
        // ---------------------------------------------------------------

        public Task<Subscription> GetCurrentAsync(int customerId)
        {
            return db.Subscriptions
                .Include(s => s.HostingPlan)
                .Where(s => s.CustomerId == customerId
                         && s.Status == SubscriptionStatus.Active)
                .OrderByDescending(s => s.StartDate)
                .FirstOrDefaultAsync();
        }

        public Task<Subscription> GetPendingAsync(int customerId)
        {
            return db.Subscriptions
                .Include(s => s.HostingPlan)
                .Where(s => s.CustomerId == customerId
                         && s.Status == SubscriptionStatus.Pending)
                .OrderByDescending(s => s.CreatedAt)
                .FirstOrDefaultAsync();
        }

        // Returns null when the customer may move to the plan, or the reason why not.
        public async Task<string> GetDowngradeBlockReasonAsync(int customerId, HostingPlan target)
        {
            int projects = await db.Projects.CountAsync(p => p.CustomerId == customerId);

            if (projects > target.MaxProjects)
            {
                return "You have " + projects + " projects, but " + target.Name +
                       " allows " + target.MaxProjects + ". Delete some projects first.";
            }

            // Storage and database limits will be checked here once CloudHub
            // records storage use and database resources.
            return null;
        }

        // ---------------------------------------------------------------
        // UC56 Upgrade
        // ---------------------------------------------------------------

        // On success, Data holds the raw payment-link token.
        public async Task<ServiceResult> StartUpgradeAsync(int customerId, int planId)
        {
            DateTime now = DateTime.UtcNow;

            Subscription current = await GetCurrentAsync(customerId);
            if (current == null)
            {
                return ServiceResult.Fail("We could not find your current plan. Please contact support.");
            }

            HostingPlan target = await db.HostingPlans
                .FirstOrDefaultAsync(p => p.HostingPlanId == planId && p.IsActive);

            if (target == null)
            {
                return ServiceResult.Fail("That plan is not available.");
            }

            if (target.MonthlyPrice <= current.HostingPlan.MonthlyPrice)
            {
                return ServiceResult.Fail(
                    "Choose a plan that costs more than your current plan. " +
                    "To move to a cheaper plan, use Downgrade.");
            }

            Customer customer = await db.Customers
                .FirstOrDefaultAsync(c => c.CustomerId == customerId);

            if (customer == null)
            {
                return ServiceResult.Fail("Account not found.");
            }

            return await InTransactionAsync(async () =>
            {
                // Never replace an invoice with an unresolved gateway attempt.
                string paymentBlock = await GetPendingPaymentBlockAsync(customerId);
                if (paymentBlock != null) return ServiceResult.Fail(paymentBlock);
                await VoidPendingAsync(customerId, now);

                Subscription pending = new Subscription
                {
                    CustomerId = customerId,
                    HostingPlanId = target.HostingPlanId,
                    Status = SubscriptionStatus.Pending,
                    StartDate = now,
                    CreatedAt = now
                };
                db.Subscriptions.Add(pending);

                Invoice invoice;
                string rawToken = AddPlanInvoice(
                    customer, pending, target, "Upgrade",
                    target.Name + " plan, monthly subscription (upgrade from " +
                        current.HostingPlan.Name + ")",
                    now, out invoice);

                await db.SaveChangesAsync();

                invoice.InvoiceNumber = BuildInvoiceNumber(now, invoice.InvoiceId);
                await db.SaveChangesAsync();

                return ServiceResult.Ok(null, rawToken);
            });
        }

        // ---------------------------------------------------------------
        // UC57 Downgrade (scheduled for the renewal date)
        // ---------------------------------------------------------------

        public async Task<ServiceResult> ScheduleDowngradeAsync(int customerId, int planId)
        {
            DateTime now = DateTime.UtcNow;

            Subscription current = await GetCurrentAsync(customerId);
            if (current == null)
            {
                return ServiceResult.Fail("We could not find your current plan. Please contact support.");
            }

            if (current.HostingPlan.MonthlyPrice <= 0)
            {
                return ServiceResult.Fail("Starter is our lowest plan, so there is nothing to downgrade to.");
            }

            HostingPlan target = await db.HostingPlans
                .FirstOrDefaultAsync(p => p.HostingPlanId == planId && p.IsActive);

            if (target == null)
            {
                return ServiceResult.Fail("That plan is not available.");
            }

            if (target.MonthlyPrice >= current.HostingPlan.MonthlyPrice)
            {
                return ServiceResult.Fail("Choose a plan that costs less than your current plan.");
            }

            string blocked = await GetDowngradeBlockReasonAsync(customerId, target);
            if (blocked != null)
            {
                return ServiceResult.Fail(blocked);
            }

            if (!current.RenewalDate.HasValue)
            {
                return ServiceResult.Fail("Your plan has no renewal date yet. Please contact support.");
            }

            current.ScheduledHostingPlanId = target.HostingPlanId;
            current.CancelAtPeriodEnd = false;
            current.CancelledAt = null;

            AddHistory(customerId, current.SubscriptionId, current.HostingPlan, target,
                "DowngradeScheduled",
                "Moves to " + target.Name + " on " + current.RenewalDate.Value.ToString("d MMM yyyy"),
                now);

            await db.SaveChangesAsync();

            return ServiceResult.Ok("Your plan will change to " + target.Name + " on " +
                current.RenewalDate.Value.ToString("d MMM yyyy") +
                ". You keep " + current.HostingPlan.Name + " until then.");
        }

        // ---------------------------------------------------------------
        // UC58 Cancel
        // ---------------------------------------------------------------

        public async Task<ServiceResult> CancelSubscriptionAsync(int customerId)
        {
            DateTime now = DateTime.UtcNow;

            Subscription current = await GetCurrentAsync(customerId);
            if (current == null)
            {
                return ServiceResult.Fail("We could not find your current plan. Please contact support.");
            }

            if (current.HostingPlan.MonthlyPrice <= 0)
            {
                return ServiceResult.Fail("The Starter plan is free, so there is nothing to cancel.");
            }

            if (current.CancelAtPeriodEnd)
            {
                return ServiceResult.Fail("Your subscription is already set to cancel.");
            }

            if (!current.RenewalDate.HasValue)
            {
                return ServiceResult.Fail("Your plan has no renewal date yet. Please contact support.");
            }

            current.CancelAtPeriodEnd = true;
            current.CancelledAt = now;
            current.ScheduledHostingPlanId = null;

            AddHistory(customerId, current.SubscriptionId, current.HostingPlan, null,
                "CancelRequested",
                "Cancels on " + current.RenewalDate.Value.ToString("d MMM yyyy"),
                now);

            await db.SaveChangesAsync();

            return ServiceResult.Ok("Your subscription will end on " +
                current.RenewalDate.Value.ToString("d MMM yyyy") +
                ". You keep " + current.HostingPlan.Name + " until then, then move to Starter.");
        }

        // Undo a scheduled downgrade or a cancellation.
        public async Task<ServiceResult> KeepCurrentPlanAsync(int customerId)
        {
            DateTime now = DateTime.UtcNow;

            Subscription current = await GetCurrentAsync(customerId);
            if (current == null)
            {
                return ServiceResult.Fail("We could not find your current plan. Please contact support.");
            }

            if (!current.CancelAtPeriodEnd && current.ScheduledHostingPlanId == null)
            {
                return ServiceResult.Fail("There is no scheduled change to undo.");
            }

            current.CancelAtPeriodEnd = false;
            current.CancelledAt = null;
            current.ScheduledHostingPlanId = null;

            AddHistory(customerId, current.SubscriptionId, current.HostingPlan, current.HostingPlan,
                "KeptPlan", "Scheduled change undone", now);

            await db.SaveChangesAsync();

            return ServiceResult.Ok("Done. You will stay on " + current.HostingPlan.Name + ".");
        }

        // Cancel an upgrade the customer has not paid for.
        public async Task<ServiceResult> CancelPendingAsync(int customerId)
        {
            DateTime now = DateTime.UtcNow;

            bool any = await db.Subscriptions.AnyAsync(s =>
                s.CustomerId == customerId && s.Status == SubscriptionStatus.Pending);

            if (!any)
            {
                return ServiceResult.Fail("You have no pending upgrade.");
            }

            ServiceResult result = await InTransactionAsync(async () =>
            {
                string paymentBlock = await GetPendingPaymentBlockAsync(customerId);
                if (paymentBlock != null) return ServiceResult.Fail(paymentBlock);
                await VoidPendingAsync(customerId, now);
                await db.SaveChangesAsync();
                return ServiceResult.Ok("Your pending upgrade was cancelled. Check billing for payment status.");
            });

            return result;
        }

        // ---------------------------------------------------------------
        // Applying changes whose renewal date has passed
        // ---------------------------------------------------------------

        // Applies a scheduled cancellation or downgrade once the paid period is over.
        // Normal renewal billing is added in a later phase.
        public async Task ApplyDueChangesAsync(int customerId)
        {
            DateTime now = DateTime.UtcNow;

            Subscription current = await GetCurrentAsync(customerId);

            if (current == null || !current.RenewalDate.HasValue || current.RenewalDate.Value > now)
            {
                return;
            }

            if (!current.CancelAtPeriodEnd && current.ScheduledHostingPlanId == null)
            {
                return;
            }

            HostingPlan starter = await db.HostingPlans
                .Where(p => p.IsActive)
                .OrderBy(p => p.MonthlyPrice)
                .FirstOrDefaultAsync();

            if (starter == null)
            {
                return;
            }

            HostingPlan scheduled = null;
            if (current.ScheduledHostingPlanId.HasValue)
            {
                int scheduledId = current.ScheduledHostingPlanId.Value;
                scheduled = await db.HostingPlans
                    .FirstOrDefaultAsync(p => p.HostingPlanId == scheduledId && p.IsActive);
            }

            Customer customer = await db.Customers
                .FirstOrDefaultAsync(c => c.CustomerId == customerId);

            await InTransactionAsync(async () =>
            {
                bool cancelled = current.CancelAtPeriodEnd;

                current.Status = cancelled ? SubscriptionStatus.Cancelled : SubscriptionStatus.Expired;
                current.EndDate = current.RenewalDate;
                current.CancelAtPeriodEnd = false;
                current.ScheduledHostingPlanId = null;

                // Everyone always has a plan: they land on Starter.
                db.Subscriptions.Add(new Subscription
                {
                    CustomerId = customerId,
                    HostingPlanId = starter.HostingPlanId,
                    Status = SubscriptionStatus.Active,
                    StartDate = now,
                    CreatedAt = now
                });

                if (cancelled)
                {
                    AddHistory(customerId, current.SubscriptionId, current.HostingPlan, starter,
                        "Cancelled", "Subscription ended", now);

                    await db.SaveChangesAsync();
                    return true;
                }

                bool downgradeToPaid = scheduled != null
                    && scheduled.MonthlyPrice > 0
                    && scheduled.HostingPlanId != starter.HostingPlanId;

                AddHistory(customerId, current.SubscriptionId, current.HostingPlan, starter,
                    "Downgraded",
                    downgradeToPaid ? "Moved to Starter until the " + scheduled.Name + " invoice is paid"
                                    : "Moved to Starter",
                    now);

                if (downgradeToPaid && customer != null)
                {
                    // The lower paid plan starts once its invoice is paid.
                    Subscription pending = new Subscription
                    {
                        CustomerId = customerId,
                        HostingPlanId = scheduled.HostingPlanId,
                        Status = SubscriptionStatus.Pending,
                        StartDate = now,
                        CreatedAt = now
                    };
                    db.Subscriptions.Add(pending);

                    Invoice invoice;
                    AddPlanInvoice(customer, pending, scheduled, "Downgrade",
                        scheduled.Name + " plan, monthly subscription (downgrade from " +
                            current.HostingPlan.Name + ")",
                        now, out invoice);

                    await db.SaveChangesAsync();

                    invoice.InvoiceNumber = BuildInvoiceNumber(now, invoice.InvoiceId);
                }

                await db.SaveChangesAsync();
                return true;
            });
        }

        // ---------------------------------------------------------------
        // Activation after verified payment (Phase 6 calls this)
        // ---------------------------------------------------------------

        // Safe to call twice for the same invoice.
        public async Task<ServiceResult> ActivatePaidInvoiceAsync(int invoiceId)
        {
            DateTime now = DateTime.UtcNow;

            Invoice invoice = await db.Invoices
                .Include(i => i.Subscription.HostingPlan)
                .FirstOrDefaultAsync(i => i.InvoiceId == invoiceId);

            if (invoice == null)
            {
                return ServiceResult.Fail("Invoice not found.");
            }

            if (invoice.Status == InvoiceStatus.Paid)
            {
                return ServiceResult.Ok("Already activated.");
            }

            if (invoice.Status != InvoiceStatus.Unpaid)
            {
                return ServiceResult.Fail("This invoice can no longer be paid.");
            }

            Subscription sub = invoice.Subscription;

            if (sub.Status != SubscriptionStatus.Pending)
            {
                return ServiceResult.Fail("The subscription for this invoice is no longer pending.");
            }

            return await InTransactionAsync(async () =>
            {
                Subscription current = await GetCurrentAsync(invoice.CustomerId);

                invoice.Status = InvoiceStatus.Paid;
                invoice.PaidAt = now;

                if (current != null && current.SubscriptionId != sub.SubscriptionId)
                {
                    current.Status = SubscriptionStatus.Expired;
                    current.EndDate = now;
                    current.CancelAtPeriodEnd = false;
                    current.ScheduledHostingPlanId = null;
                }

                sub.Status = SubscriptionStatus.Active;
                sub.StartDate = now;
                sub.RenewalDate = now.AddMonths(1);

                string action = "Activated";
                if (current != null)
                {
                    if (sub.HostingPlan.MonthlyPrice > current.HostingPlan.MonthlyPrice) action = "Upgraded";
                    else if (sub.HostingPlan.MonthlyPrice < current.HostingPlan.MonthlyPrice) action = "Downgraded";
                }

                AddHistory(invoice.CustomerId, sub.SubscriptionId,
                    current != null ? current.HostingPlan : null, sub.HostingPlan,
                    action, "Payment confirmed (" + invoice.InvoiceNumber + ")", now);

                await db.SaveChangesAsync();
                return ServiceResult.Ok();
            });
        }

        // ---------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------

        private static string BuildInvoiceNumber(DateTime now, int invoiceId)
        {
            return "CH-" + now.Year + "-" + invoiceId.ToString("D6");
        }

        // Runs the work in one database transaction, unless the caller already started one.
        private async Task<T> InTransactionAsync<T>(Func<Task<T>> work)
        {
            if (db.Database.CurrentTransaction != null)
            {
                return await work();
            }

            using (var tx = db.Database.BeginTransaction(IsolationLevel.Serializable))
            {
                T result = await work();
                tx.Commit();
                return result;
            }
        }

        // Block replacement/cancellation when Paystack may have accepted money.
        // Invoice locks are shared with PaystackPaymentProcessor. They must be
        // acquired inside a database transaction before checking attempts.
        private async Task<string> GetPendingPaymentBlockAsync(int customerId)
        {
            var invoiceIds = await db.Invoices
                .Where(i => i.CustomerId == customerId &&
                    i.Status == InvoiceStatus.Unpaid &&
                    i.Subscription.Status == SubscriptionStatus.Pending)
                .Select(i => i.InvoiceId)
                .OrderBy(id => id)
                .ToListAsync();

            foreach (int invoiceId in invoiceIds)
            {
                int lockResult = await db.Database.SqlQuery<int>(
                    "DECLARE @result int; EXEC @result = sp_getapplock " +
                    "@Resource=@resource, @LockMode='Exclusive', " +
                    "@LockOwner='Transaction', @LockTimeout=15000; SELECT @result;",
                    new SqlParameter("@resource", "CloudHubInvoice:" + invoiceId))
                    .SingleAsync();

                if (lockResult < 0)
                    return "Payment processing is busy. Please try again shortly.";

                bool unresolved = await db.PaymentTransactions.AnyAsync(p =>
                    p.InvoiceId == invoiceId &&
                    (p.Status == PaymentTransactionStatus.Pending ||
                     p.Status == PaymentTransactionStatus.Successful ||
                     p.Status == PaymentTransactionStatus.Abandoned));

                if (unresolved)
                    return "A previous payment needs verification before changing this upgrade. Please check billing or contact support.";
            }
            return null;
        }

        // Cancels unpaid upgrades: pending subscription, unpaid invoices,
        // open payment attempts and unused payment links.
        private async Task VoidPendingAsync(int customerId, DateTime now)
        {
            List<Subscription> pending = await db.Subscriptions
                .Where(s => s.CustomerId == customerId
                         && s.Status == SubscriptionStatus.Pending)
                .ToListAsync();

            foreach (Subscription sub in pending)
            {
                sub.Status = SubscriptionStatus.Cancelled;
                sub.EndDate = now;

                int subId = sub.SubscriptionId;

                List<Invoice> invoices = await db.Invoices
                    .Where(i => i.SubscriptionId == subId && i.Status == InvoiceStatus.Unpaid)
                    .ToListAsync();

                foreach (Invoice inv in invoices)
                {
                    inv.Status = InvoiceStatus.Void;

                    int invId = inv.InvoiceId;

                    List<PaymentTransaction> attempts = await db.PaymentTransactions
                        .Where(t => t.InvoiceId == invId
                                 && (t.Status == PaymentTransactionStatus.Initialized
                                  || t.Status == PaymentTransactionStatus.Pending))
                        .ToListAsync();

                    foreach (PaymentTransaction t in attempts)
                    {
                        t.Status = PaymentTransactionStatus.Abandoned;
                    }

                    List<PaymentAccessToken> links = await db.PaymentAccessTokens
                        .Where(t => t.InvoiceId == invId && t.UsedAt == null)
                        .ToListAsync();

                    foreach (PaymentAccessToken link in links)
                    {
                        link.UsedAt = now;
                    }
                }
            }
        }

        // Adds an invoice, an Initialized payment record and a payment link.
        // Returns the raw link token. The caller saves, then sets the invoice number.
        private string AddPlanInvoice(Customer customer, Subscription subscription,
            HostingPlan plan, string reason, string description, DateTime now,
            out Invoice invoice)
        {
            invoice = new Invoice
            {
                CustomerId = customer.CustomerId,
                Subscription = subscription,

                InvoiceNumber = "TMP-" + Guid.NewGuid().ToString("N").Substring(0, 20),

                HostingPlanId = plan.HostingPlanId,
                PlanName = plan.Name,
                Description = description,
                Reason = reason,
                Amount = plan.MonthlyPrice,
                Currency = Currency,
                CustomerName = customer.FirstName + " " + customer.LastName,
                CustomerEmail = customer.EmailAddress,

                Status = InvoiceStatus.Unpaid,
                InvoiceDate = now,
                DueDate = now.AddDays(7),
                CreatedAt = now
            };
            db.Invoices.Add(invoice);

            db.PaymentTransactions.Add(new PaymentTransaction
            {
                Invoice = invoice,
                CustomerId = customer.CustomerId,
                Reference = "CHP" + Guid.NewGuid().ToString("N"),
                Provider = "Paystack",
                Amount = invoice.Amount,
                Currency = invoice.Currency,
                Status = PaymentTransactionStatus.Initialized,
                InitializedAt = now,
                CreatedAt = now
            });

            string raw = VerificationTokenService.GenerateToken();

            db.PaymentAccessTokens.Add(new PaymentAccessToken
            {
                Invoice = invoice,
                TokenHash = VerificationTokenService.HashToken(raw),
                CreatedAt = now,
                ExpiresAt = now.AddMinutes(30)
            });

            return raw;
        }

        private void AddHistory(int customerId, int? subscriptionId,
            HostingPlan from, HostingPlan to, string action, string reason, DateTime now)
        {
            HostingPlan shown = to ?? from;

            db.SubscriptionHistories.Add(new SubscriptionHistory
            {
                CustomerId = customerId,
                SubscriptionId = subscriptionId,
                FromPlanId = from != null ? (int?)from.HostingPlanId : null,
                FromPlanName = from != null ? from.Name : null,
                ToPlanId = shown.HostingPlanId,
                ToPlanName = shown.Name,
                Action = action,
                Reason = reason,
                ChangedAt = now
            });
        }
    }
}