using System;
using System.Data.Entity;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Mvc;
using System.Web.Security;
using CloudHub.Models;
using CloudHub.Models.ViewModels;

namespace CloudHub.Controllers
{
    [Authorize]
    public class BillingController : Controller
    {
        private const int PageSize = 10;

        private readonly CloudHubDbContext db = new CloudHubDbContext();

        // Same pattern as SubscriptionController — sets ViewBag.UserFullName
        // and ViewBag.ActivePage for the dashboard layout.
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

            ViewBag.UserFullName = customer.FirstName + " " + customer.LastName;
            ViewBag.ActivePage = "billing";

            return customer.CustomerId;
        }

        private ActionResult SignedOut()
        {
            FormsAuthentication.SignOut();
            return RedirectToAction("Login", "CustomerAccount");
        }

        // ==========================================
        // UC60 - INVOICE LIST
        // ==========================================

        // GET: Billing/Invoices?page=1
        [HttpGet]
        public async Task<ActionResult> Invoices(int page = 1)
        {
            int? customerId = await GetCustomerIdAsync();
            if (customerId == null) return SignedOut();
            int id = customerId.Value;

            int total = await db.Invoices.CountAsync(i => i.CustomerId == id);
            int pages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
            page = Math.Max(1, Math.Min(page, pages));

            var items = await db.Invoices
                .Where(i => i.CustomerId == id)
                .OrderByDescending(i => i.CreatedAt)
                .Skip((page - 1) * PageSize)
                .Take(PageSize)
                .ToListAsync();

            return View(new InvoiceListViewModel
            {
                Items = items,
                Page = page,
                TotalPages = pages
            });
        }

        // ==========================================
        // UC61 - INVOICE DETAIL
        // ==========================================

        // GET: Billing/InvoiceDetail?id=5
        [HttpGet]
        public async Task<ActionResult> InvoiceDetail(int id)
        {
            int? customerId = await GetCustomerIdAsync();
            if (customerId == null) return SignedOut();

            Invoice invoice = await db.Invoices
                .FirstOrDefaultAsync(i => i.InvoiceId == id && i.CustomerId == customerId.Value);

            if (invoice == null)
            {
                return HttpNotFound();
            }

            var attempts = await db.PaymentTransactions
                .Where(t => t.InvoiceId == id)
                .OrderByDescending(t => t.CreatedAt)
                .ToListAsync();

            return View(new InvoiceDetailViewModel
            {
                Invoice = invoice,
                Attempts = attempts
            });
        }

        // ==========================================
        // UC64 - PAYMENT HISTORY
        // ==========================================

        // GET: Billing/PaymentHistory?page=1
        [HttpGet]
        public async Task<ActionResult> PaymentHistory(int page = 1)
        {
            int? customerId = await GetCustomerIdAsync();
            if (customerId == null) return SignedOut();
            int id = customerId.Value;

            int total = await db.PaymentTransactions.CountAsync(t => t.CustomerId == id);
            int pages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
            page = Math.Max(1, Math.Min(page, pages));

            var items = await db.PaymentTransactions
                .Include(t => t.Invoice)
                .Where(t => t.CustomerId == id)
                .OrderByDescending(t => t.CreatedAt)
                .Skip((page - 1) * PageSize)
                .Take(PageSize)
                .ToListAsync();

            return View(new PaymentHistoryViewModel
            {
                Items = items,
                Page = page,
                TotalPages = pages
            });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { db.Dispose(); }
            base.Dispose(disposing);
        }
    }
}