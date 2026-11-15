using CloudHub.Models;
using CloudHub.Models.ViewModels;
using CloudHub.Services;
using System;
using System.Data.Entity;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Mvc;

namespace CloudHub.Controllers
{
    [AllowAnonymous]
    public class PaymentController : Controller
    {
        private readonly CloudHubDbContext db = new CloudHubDbContext();

        // Keep existing links working; Start now opens method selection.
        [HttpGet]
        public ActionResult Start(string token)
        {
            return RedirectToAction("ChoosePaymentMethod", new { token });
        }

        [HttpGet]
        public async Task<ActionResult> ChoosePaymentMethod(string token)
        {
            var invoice = await GetEligibleInvoiceAsync(token);
            if (invoice == null) return View("LinkExpired");
            ViewBag.Token = token;
            ViewBag.Invoice = invoice;
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> ChoosePaymentMethod(string token, string method)
        {
            var invoice = await GetEligibleInvoiceAsync(token);
            if (invoice == null) return View("LinkExpired");
            if (method != "card" && method != "eft")
            {
                ModelState.AddModelError("", "Choose an available payment method.");
                ViewBag.Token = token;
                ViewBag.Invoice = invoice;
                return View();
            }

            var attempt = await db.PaymentTransactions
                .Where(p => p.InvoiceId == invoice.InvoiceId &&
                    p.CustomerId == invoice.CustomerId &&
                    p.Status == PaymentTransactionStatus.Initialized)
                .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync();
            if (attempt == null || attempt.Provider != "Paystack" ||
                attempt.Amount != invoice.Amount ||
                attempt.Currency != invoice.Currency || invoice.Amount <= 0)
                return new HttpStatusCodeResult(409, "Payment details do not match the invoice.");

            // Keep token valid if gateway initialization fails.
            var hash = VerificationTokenService.HashToken(token);
            var access = await db.PaymentAccessTokens.FirstOrDefaultAsync(t =>
                t.TokenHash == hash && t.UsedAt == null && t.ExpiresAt > DateTime.UtcNow);
            if (access == null) return View("LinkExpired");

            try
            {
                // Callback must be reachable by the customer's browser over HTTPS.
                var callbackUrl = Url.Action("Callback", "Payment", null, Request.Url.Scheme);
                var checkoutUrl = await new PaystackService().InitializeAsync(
                    invoice.CustomerEmail, invoice.Amount, invoice.Currency,
                    attempt.Reference, callbackUrl, method);

                attempt.Status = PaymentTransactionStatus.Pending;
                access.UsedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();

                if (Session["CloudHubRegistrationCheckout"] != null)
                {
                    Session["CloudHubRegistrationPaymentReference"] = attempt.Reference;
                    Session.Remove("CloudHubRegistrationCheckout");
                }
                return Redirect(checkoutUrl);
            }
            catch (Exception ex)
            {
                Trace.TraceError("Paystack checkout initialization: " + ex);
                ModelState.AddModelError("", "Checkout could not be opened. Please try again later.");
                ViewBag.Token = token;
                ViewBag.Invoice = invoice;
                return View();
            }
        }

        private async Task<Invoice> GetEligibleInvoiceAsync(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            var hash = VerificationTokenService.HashToken(token);
            var access = await db.PaymentAccessTokens.Include(t => t.Invoice)
                .FirstOrDefaultAsync(t => t.TokenHash == hash &&
                    t.UsedAt == null && t.ExpiresAt > DateTime.UtcNow);
            if (access == null || access.Invoice == null ||
                access.Invoice.Status != InvoiceStatus.Unpaid) return null;
            var invoice = access.Invoice;
            bool verified = await db.Customers.AnyAsync(c =>
                c.CustomerId == invoice.CustomerId && c.IsActive && c.IsEmailVerified);
            bool pending = await db.Subscriptions.AnyAsync(s =>
                s.SubscriptionId == invoice.SubscriptionId &&
                s.CustomerId == invoice.CustomerId &&
                s.Status == SubscriptionStatus.Pending);
            return verified && pending ? invoice : null;
        }


        [HttpGet]
        public async Task<ActionResult> Callback(string reference)
        {
            if (string.IsNullOrWhiteSpace(reference))
                return new HttpStatusCodeResult(400);

            // Confirm this callback belongs to the registration
            // checkout previously started in this browser.
            string registrationReference =
                Session["CloudHubRegistrationPaymentReference"] as string;

            bool registrationCheckout =
                string.Equals(
                    registrationReference,
                    reference,
                    StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(registrationReference);

            try
            {
                var processor = new PaystackPaymentProcessor();

                // Check the prior state before reconciliation. A repeated callback
                // must not trigger another welcome email.
                var prior = await db.PaymentTransactions
                    .Include(p => p.Invoice)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Reference == reference);
                bool wasAlreadyConfirmed = prior != null &&
                    prior.Status == PaymentTransactionStatus.Successful &&
                    prior.Invoice != null && prior.Invoice.Status == InvoiceStatus.Paid;

                ServiceResult result =
                    await processor.ConfirmAsync(reference);

                // Only a newly confirmed registration payment can send the
                // paid-plan welcome email. Never block confirmation on SMTP.
                if (result.Succeeded && !wasAlreadyConfirmed &&
                    prior != null && prior.Invoice != null &&
                    prior.Invoice.Reason == "Registration")
                {
                    try
                    {
                        var completed = await db.PaymentTransactions
                            .Include(p => p.Invoice)
                            .AsNoTracking()
                            .FirstOrDefaultAsync(p => p.Reference == reference);
                        if (completed != null && completed.Invoice != null &&
                            completed.Status == PaymentTransactionStatus.Successful &&
                            completed.Invoice.Status == InvoiceStatus.Paid)
                        {
                            bool active = await db.Subscriptions.AnyAsync(s =>
                                s.SubscriptionId == completed.Invoice.SubscriptionId &&
                                s.CustomerId == completed.CustomerId &&
                                s.Status == SubscriptionStatus.Active);
                            var customer = await db.Customers.FirstOrDefaultAsync(c =>
                                c.CustomerId == completed.CustomerId &&
                                c.IsActive && c.IsEmailVerified);
                            if (active && customer != null)
                            {
                                string loginUrl = Url.Action("Login", "CustomerAccount",
                                    null, Request.Url.Scheme);
                                await new EmailService().SendWelcomeEmailAsync(
                                    customer.EmailAddress, customer.FirstName,
                                    completed.Invoice.PlanName, loginUrl);
                            }
                        }
                    }
                    catch (Exception emailEx)
                    {
                        Trace.TraceError("Paid registration welcome email failed: " + emailEx);
                    }
                }

                System.Diagnostics.Trace.TraceInformation(
                    "Payment callback: Reference=" + reference +
                    ", Succeeded=" + result.Succeeded +
                    ", Message=" + result.Message);

                if (registrationCheckout)
                {
                    // Keep the reference in the session so the
                    // confirmation page can check the database.
                    return RedirectToAction(
                        "PaymentConfirmation",
                        new { reference = reference });
                }

                if (result.Succeeded)
                {
                    TempData["SubMessage"] =
                        "Payment confirmed successfully.";

                    return RedirectToAction(
                        "Index", "Subscription");
                }

                TempData["SubError"] =
                    "Payment needs confirmation or review. " +
                    "Do not pay again until its status is checked.";

                return RedirectToAction(
                    "Invoices", "Billing");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    "Paystack callback failed: " + ex);

                return new HttpStatusCodeResult(
                    503,
                    "Payment verification is temporarily unavailable. " +
                    "Do not make another payment yet.");
            }
        }


        [HttpGet]
        public async Task<ActionResult> PaymentConfirmation(
            string reference)
        {
            if (string.IsNullOrWhiteSpace(reference))
                return RedirectToAction(
                    "Login", "CustomerAccount");

            // A payment reference alone does not grant access
            // to another customer's invoice information.
            string registrationReference =
                Session["CloudHubRegistrationPaymentReference"] as string;

            bool authorizedByRegistration =
                !string.IsNullOrWhiteSpace(registrationReference) &&
                string.Equals(
                    registrationReference,
                    reference,
                    StringComparison.Ordinal);

            var payment = await db.PaymentTransactions
                .Include(p => p.Invoice)
                .FirstOrDefaultAsync(p =>
                    p.Reference == reference);

            if (payment == null || payment.Invoice == null)
                return HttpNotFound();

            bool authorizedByLogin = false;

            if (User.Identity.IsAuthenticated)
            {
                string email = User.Identity.Name;

                authorizedByLogin = await db.Customers
                    .AnyAsync(c =>
                        c.CustomerId == payment.CustomerId &&
                        c.EmailAddress == email &&
                        c.IsActive);
            }

            if (!authorizedByRegistration && !authorizedByLogin)
                return new HttpStatusCodeResult(403);

            var invoice = payment.Invoice;

            var subscription = await db.Subscriptions
                .FirstOrDefaultAsync(s =>
                    s.SubscriptionId == invoice.SubscriptionId &&
                    s.CustomerId == invoice.CustomerId);

            bool paid =
                payment.Status ==
                    PaymentTransactionStatus.Successful &&
                invoice.Status == InvoiceStatus.Paid &&
                subscription != null &&
                subscription.Status == SubscriptionStatus.Active;

            var model = new RegistrationResultViewModel
            {
                IsPaidPlan = true,
                Reference = payment.Reference,
                PlanName = invoice.PlanName,
                InvoiceNumber = invoice.InvoiceNumber,
                Amount = invoice.Amount,
                InvoiceStatus = invoice.Status,
                PaymentStatus = payment.Status,
                Email = invoice.CustomerEmail
            };

            // Only the server determines whether the payment
            // and subscription are fully confirmed.
            ViewBag.SubscriptionActivated = paid;

            return View(model);
        }


        // Do not initiate a second payment when an earlier attempt is unresolved.
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> Retry(string reference)
        {
            if (string.IsNullOrWhiteSpace(reference)) return new HttpStatusCodeResult(400);
            var customer = await db.Customers.FirstOrDefaultAsync(c =>
                c.EmailAddress == User.Identity.Name && c.IsActive);
            if (customer == null) return new HttpStatusCodeResult(403);
            var old = await db.PaymentTransactions.Include(p => p.Invoice)
                .FirstOrDefaultAsync(p => p.Reference == reference &&
                    p.CustomerId == customer.CustomerId);
            if (old == null || old.Invoice == null ||
                old.Invoice.CustomerId != customer.CustomerId) return HttpNotFound();
            if (old.Status == PaymentTransactionStatus.Pending ||
                old.Status == PaymentTransactionStatus.Successful ||
                old.Status == PaymentTransactionStatus.Abandoned)
            {
                var outcome = await new PaystackPaymentProcessor().ConfirmAsync(reference);
                return new HttpStatusCodeResult(409, outcome.Succeeded
                    ? "Payment has already been confirmed. Refresh your billing page."
                    : "Previous payment needs review. Do not pay again yet.");
            }
            if (old.Invoice.Status != InvoiceStatus.Unpaid ||
                (old.Status != PaymentTransactionStatus.Initialized &&
                 old.Status != PaymentTransactionStatus.Failed))
                return new HttpStatusCodeResult(409);
            bool pending = await db.Subscriptions.AnyAsync(s =>
                s.SubscriptionId == old.Invoice.SubscriptionId &&
                s.CustomerId == customer.CustomerId && s.Status == SubscriptionStatus.Pending);
            if (!pending) return new HttpStatusCodeResult(409);

            var now = DateTime.UtcNow;
            using (var tx = db.Database.BeginTransaction())
            {
                var links = await db.PaymentAccessTokens.Where(t =>
                    t.InvoiceId == old.InvoiceId && t.UsedAt == null).ToListAsync();
                foreach (var link in links) link.UsedAt = now;
                var raw = VerificationTokenService.GenerateToken();
                db.PaymentAccessTokens.Add(new PaymentAccessToken
                {
                    InvoiceId = old.InvoiceId,
                    TokenHash = VerificationTokenService.HashToken(raw),
                    CreatedAt = now,
                    ExpiresAt = now.AddMinutes(30)
                });
                db.PaymentTransactions.Add(new PaymentTransaction
                {
                    InvoiceId = old.InvoiceId,
                    CustomerId = customer.CustomerId,
                    Reference = "CHP" + Guid.NewGuid().ToString("N"),
                    Provider = "Paystack",
                    Amount = old.Invoice.Amount,
                    Currency = old.Invoice.Currency,
                    Status = PaymentTransactionStatus.Initialized,
                    InitializedAt = now,
                    CreatedAt = now
                });
                await db.SaveChangesAsync();
                tx.Commit();
                return RedirectToAction("ChoosePaymentMethod", new { token = raw });
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}
