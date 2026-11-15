using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Mvc;
using System.Web.Security;
using CloudHub.Models;
using CloudHub.Models.ViewModels;
using CloudHub.Services;

namespace CloudHub.Controllers
{
    [Authorize]
    public class SubscriptionController : Controller
    {
        private const int HistoryPageSize = 10;

        private readonly CloudHubDbContext db = new CloudHubDbContext();
        private readonly SubscriptionService service;

        public SubscriptionController()
        {
            service = new SubscriptionService(db);
        }

        // The login stores the customer's email in the auth cookie.
        private async Task<int?> GetCustomerIdAsync()
        {
            string email = User.Identity.Name;

            var customer = await db.Customers
                .Where(c => c.EmailAddress == email && c.IsActive)
                .Select(c => new { c.CustomerId, c.FirstName, c.LastName })
                .FirstOrDefaultAsync();

            if (customer == null)
            {
                return null;
            }

            // Read by the dashboard layout (sidebar highlight and user menu)
            ViewBag.UserFullName = customer.FirstName + " " + customer.LastName;
            ViewBag.ActivePage = "subscription";

            return customer.CustomerId;
        }

        private ActionResult SignedOut()
        {
            FormsAuthentication.SignOut();
            return RedirectToAction("Login", "CustomerAccount");
        }

        // ==========================================
        // UC55 - VIEW CURRENT SUBSCRIPTION
        // ==========================================

        // GET: Subscription
        [HttpGet]
        public async Task<ActionResult> Index()
        {
            int? customerId = await GetCustomerIdAsync();
            if (customerId == null) return SignedOut();
            int id = customerId.Value;

            await service.ApplyDueChangesAsync(id);

            var vm = new SubscriptionOverviewViewModel();
            vm.Current = await service.GetCurrentAsync(id);
            vm.Pending = await service.GetPendingAsync(id);
            vm.ProjectCount = await db.Projects.CountAsync(p => p.CustomerId == id);

            vm.LatestInvoice = await db.Invoices
                .Where(i => i.CustomerId == id)
                .OrderByDescending(i => i.CreatedAt)
                .FirstOrDefaultAsync();

            if (vm.Pending != null)
            {
                int pendingId = vm.Pending.SubscriptionId;

                vm.PendingInvoice = await db.Invoices
                    .Where(i => i.SubscriptionId == pendingId
                             && i.Status == InvoiceStatus.Unpaid)
                    .OrderByDescending(i => i.CreatedAt)
                    .FirstOrDefaultAsync();

                if (vm.PendingInvoice != null)
                {
                    int invoiceId = vm.PendingInvoice.InvoiceId;

                    vm.PendingPayment = await db.PaymentTransactions
                        .Where(t => t.InvoiceId == invoiceId)
                        .OrderByDescending(t => t.CreatedAt)
                        .FirstOrDefaultAsync();
                }
            }

            if (vm.Current != null)
            {
                if (vm.Current.ScheduledHostingPlanId.HasValue)
                {
                    int scheduledId = vm.Current.ScheduledHostingPlanId.Value;
                    vm.ScheduledPlan = await db.HostingPlans
                        .FirstOrDefaultAsync(p => p.HostingPlanId == scheduledId);
                }

                decimal currentPrice = vm.Current.HostingPlan.MonthlyPrice;

                List<HostingPlan> plans = await db.HostingPlans
                    .Where(p => p.IsActive)
                    .OrderBy(p => p.DisplayOrder)
                    .ToListAsync();

                vm.UpgradePlans = plans.Where(p => p.MonthlyPrice > currentPrice).ToList();
                vm.DowngradePlans = plans.Where(p => p.MonthlyPrice < currentPrice).ToList();

                foreach (HostingPlan p in vm.DowngradePlans)
                {
                    string reason = await service.GetDowngradeBlockReasonAsync(id, p);
                    if (reason != null) vm.BlockedPlans[p.HostingPlanId] = reason;
                }
            }

            return View(vm);
        }

        // ==========================================
        // UC56 / UC57 - UPGRADE OR DOWNGRADE
        // ==========================================

        // GET: Subscription/ChangePlan?planId=3  (confirmation page)
        [HttpGet]
        public async Task<ActionResult> ChangePlan(int planId)
        {
            int? customerId = await GetCustomerIdAsync();
            if (customerId == null) return SignedOut();

            Subscription current = await service.GetCurrentAsync(customerId.Value);
            HostingPlan target = await db.HostingPlans
                .FirstOrDefaultAsync(p => p.HostingPlanId == planId && p.IsActive);

            if (current == null || target == null
                || target.MonthlyPrice == current.HostingPlan.MonthlyPrice)
            {
                TempData["SubError"] = "That plan change is not available.";
                return RedirectToAction("Index");
            }

            var vm = new ChangePlanViewModel
            {
                IsUpgrade = target.MonthlyPrice > current.HostingPlan.MonthlyPrice,
                CurrentPlan = current.HostingPlan,
                TargetPlan = target,
                RenewalDate = current.RenewalDate
            };

            if (!vm.IsUpgrade)
            {
                vm.Blocked = await service.GetDowngradeBlockReasonAsync(customerId.Value, target);
            }

            return View(vm);
        }

        // POST: Subscription/ChangePlan
        [HttpPost]
        [ActionName("ChangePlan")]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> ChangePlanConfirmed(int planId)
        {
            int? customerId = await GetCustomerIdAsync();
            if (customerId == null) return SignedOut();

            Subscription current = await service.GetCurrentAsync(customerId.Value);
            HostingPlan target = await db.HostingPlans
                .FirstOrDefaultAsync(p => p.HostingPlanId == planId && p.IsActive);

            if (current == null || target == null)
            {
                TempData["SubError"] = "That plan change is not available.";
                return RedirectToAction("Index");
            }

            if (target.MonthlyPrice > current.HostingPlan.MonthlyPrice)
            {
                ServiceResult upgrade = await service.StartUpgradeAsync(customerId.Value, planId);

                if (!upgrade.Succeeded)
                {
                    TempData["SubError"] = upgrade.Message;
                    return RedirectToAction("Index");
                }

                // Go and pay. (Phase 6 makes this open Paystack checkout.)
                return RedirectToAction("Start", "Payment", new { token = upgrade.Data });
            }

            ServiceResult downgrade = await service.ScheduleDowngradeAsync(customerId.Value, planId);

            if (downgrade.Succeeded) TempData["SubMessage"] = downgrade.Message;
            else TempData["SubError"] = downgrade.Message;

            return RedirectToAction("Index");
        }

        // ==========================================
        // UC58 - CANCEL
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> Cancel()
        {
            int? customerId = await GetCustomerIdAsync();
            if (customerId == null) return SignedOut();

            ServiceResult result = await service.CancelSubscriptionAsync(customerId.Value);

            if (result.Succeeded) TempData["SubMessage"] = result.Message;
            else TempData["SubError"] = result.Message;

            return RedirectToAction("Index");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> KeepPlan()
        {
            int? customerId = await GetCustomerIdAsync();
            if (customerId == null) return SignedOut();

            ServiceResult result = await service.KeepCurrentPlanAsync(customerId.Value);

            if (result.Succeeded) TempData["SubMessage"] = result.Message;
            else TempData["SubError"] = result.Message;

            return RedirectToAction("Index");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> CancelPending()
        {
            int? customerId = await GetCustomerIdAsync();
            if (customerId == null) return SignedOut();

            ServiceResult result = await service.CancelPendingAsync(customerId.Value);

            if (result.Succeeded) TempData["SubMessage"] = result.Message;
            else TempData["SubError"] = result.Message;

            return RedirectToAction("Index");
        }

        // ==========================================
        // UC59 - SUBSCRIPTION HISTORY
        // ==========================================

        // GET: Subscription/History?page=1
        [HttpGet]
        public async Task<ActionResult> History(int page = 1)
        {
            int? customerId = await GetCustomerIdAsync();
            if (customerId == null) return SignedOut();
            int id = customerId.Value;

            int total = await db.SubscriptionHistories.CountAsync(h => h.CustomerId == id);
            int pages = Math.Max(1, (int)Math.Ceiling(total / (double)HistoryPageSize));
            page = Math.Max(1, Math.Min(page, pages));

            List<SubscriptionHistory> items = await db.SubscriptionHistories
                .Where(h => h.CustomerId == id)
                .OrderByDescending(h => h.ChangedAt)
                .ThenByDescending(h => h.SubscriptionHistoryId)
                .Skip((page - 1) * HistoryPageSize)
                .Take(HistoryPageSize)
                .ToListAsync();

            return View(new SubscriptionHistoryViewModel
            {
                Items = items,
                Page = page,
                TotalPages = pages
            });
        }

#if DEBUG
        // ==========================================================
        // TEST ONLY. Pretends a payment was verified, so you can try
        // upgrades before Paystack exists. It is compiled out of Release
        // builds. DELETE THIS ACTION (and the button in Index.cshtml) in
        // Phase 6, when real verified payments take over.
        // ==========================================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> DevMarkPaid(int invoiceId)
        {
            int? customerId = await GetCustomerIdAsync();
            if (customerId == null) return SignedOut();

            bool owns = await db.Invoices.AnyAsync(i =>
                i.InvoiceId == invoiceId && i.CustomerId == customerId.Value);

            if (!owns)
            {
                return HttpNotFound();
            }

            ServiceResult result = await service.ActivatePaidInvoiceAsync(invoiceId);

            if (result.Succeeded) TempData["SubMessage"] = "TEST: payment simulated and plan activated.";
            else TempData["SubError"] = result.Message;

            return RedirectToAction("Index");
        }
#endif

        protected override void Dispose(bool disposing)
        {
            if (disposing) { db.Dispose(); }
            base.Dispose(disposing);
        }
    }
}