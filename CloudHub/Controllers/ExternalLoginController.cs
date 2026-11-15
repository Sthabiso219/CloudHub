
using CloudHub.Models;
using CloudHub.Models.ViewModels;
using CloudHub.Services;
using Microsoft.Owin.Security;
using System;
using System.Data.Entity;
using System.Diagnostics;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web;
using System.Web.Helpers;
using System.Web.Mvc;
using System.Web.Security;

namespace CloudHub.Controllers
{
    [AllowAnonymous]
    public class ExternalLoginController : Controller
    {
        private readonly CloudHubDbContext db =
            new CloudHubDbContext();

        private const string ExternalCookie = "ExternalCookie";
        private const string GoogleProvider = "Google";
        private const string TermsVersion = "2026-11-12";

        private IAuthenticationManager Authentication
        {
            get { return HttpContext.GetOwinContext().Authentication; }
        }

        // ==========================================
        // GOOGLE AUTHENTICATION
        // ==========================================

        [HttpGet]
        public ActionResult Google()
        {
            string callbackUrl = Url.Action(
                "GoogleCallback",
                "ExternalLogin",
                null,
                Request.Url.Scheme);

            Authentication.Challenge(
                new AuthenticationProperties
                {
                    RedirectUri = callbackUrl
                },
                GoogleProvider);

            // Let OWIN handle the 401 Google OAuth challenge.
            // Otherwise ASP.NET Forms Authentication can rewrite it
            // to /CustomerAccount/Login?ReturnUrl=...
            Response.SuppressFormsAuthenticationRedirect = true;
            return new HttpUnauthorizedResult();
        }

        [HttpGet]
        public async Task<ActionResult> GoogleCallback()
        {
            var ticket = await Authentication.AuthenticateAsync(
                ExternalCookie);

            if (ticket == null || ticket.Identity == null ||
                !ticket.Identity.IsAuthenticated)
            {
                return LoginError(
                    "Google authentication was unsuccessful.");
            }

            var identity = ticket.Identity;

            // The external identity must be issued by Google.
            var providerClaim = identity.FindFirst(
                ClaimTypes.NameIdentifier);

            var emailClaim = identity.FindFirst(
                ClaimTypes.Email);

            if (providerClaim == null ||
                string.IsNullOrWhiteSpace(providerClaim.Value) ||
                emailClaim == null ||
                string.IsNullOrWhiteSpace(emailClaim.Value))
            {
                Authentication.SignOut(ExternalCookie);

                return LoginError(
                    "Google did not provide the required account details.");
            }

            string providerId = providerClaim.Value;
            string email = emailClaim.Value.Trim().ToLowerInvariant();
            string name = identity.FindFirst(ClaimTypes.Name)?.Value
                ?? string.Empty;

            Authentication.SignOut(ExternalCookie);

            var linkedAccount = await db.CustomerExternalLogins
                .Include(x => x.Customer)
                .FirstOrDefaultAsync(x =>
                    x.Provider == GoogleProvider &&
                    x.ProviderUserId == providerId);

            if (linkedAccount != null)
            {
                var customer = linkedAccount.Customer;

                if (customer == null || !customer.IsActive)
                {
                    return LoginError(
                        "This CloudHub account is unavailable.");
                }

                if (!customer.IsEmailVerified)
                {
                    Session["RegistrationCustomerId"] =
                        customer.CustomerId;

                    return RedirectToAction(
                        "VerifyOtp", "CustomerAccount");
                }

                FormsAuthentication.SetAuthCookie(
                    customer.EmailAddress, false);

                return RedirectToAction(
                    "Index", "CustomerDashboard");
            }

            // Do not automatically link accounts by email.
            // Existing customers must prove ownership of
            // their CloudHub account before linking Google.
            bool emailExists = await db.Customers.AnyAsync(c =>
                c.EmailAddress == email);

            if (emailExists)
            {
                return LoginError(
                    "This email is already registered with CloudHub. " +
                    "Sign in using your existing method before " +
                    "linking your Google account.");
            }

            Session["GooglePendingId"] = providerId;
            Session["GooglePendingEmail"] = email;
            Session["GooglePendingName"] = name;
            Session["GooglePendingAt"] = DateTime.UtcNow;

            return RedirectToAction("GoogleRegister");
        }

        // ==========================================
        // GOOGLE REGISTRATION GET
        // ==========================================

        [HttpGet]
        public async Task<ActionResult> GoogleRegister()
        {
            if (!HasPendingGoogleIdentity())
            {
                return RedirectToAction(
                    "Login", "CustomerAccount");
            }

            await PopulatePlansAsync();

            string fullName =
                Session["GooglePendingName"] as string
                ?? string.Empty;

            string[] parts = fullName.Split(
                new[] { ' ' },
                StringSplitOptions.RemoveEmptyEntries);

            var model = new GoogleRegisterViewModel
            {
                FirstName = parts.Length > 0
                    ? parts[0] : string.Empty,

                LastName = parts.Length > 1
                    ? string.Join(" ", parts.Skip(1))
                    : string.Empty,

                AccountType = "Individual"
            };

            var starter = await db.HostingPlans
                .Where(p => p.IsActive && p.MonthlyPrice == 0)
                .OrderBy(p => p.DisplayOrder)
                .FirstOrDefaultAsync();

            if (starter != null)
                model.SelectedPlanId = starter.HostingPlanId;

            ViewBag.GoogleEmail =
                Session["GooglePendingEmail"] as string;

            return View(model);
        }

        // ==========================================
        // GOOGLE REGISTRATION POST
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> GoogleRegister(
            GoogleRegisterViewModel model)
        {
            if (!HasPendingGoogleIdentity())
            {
                return RedirectToAction(
                    "Login", "CustomerAccount");
            }

            await PopulatePlansAsync();

            string providerId =
                Session["GooglePendingId"] as string;

            string email =
                (Session["GooglePendingEmail"] as string)
                ?.Trim().ToLowerInvariant();

            ViewBag.GoogleEmail = email;

            if (model == null)
                return RedirectToAction("GoogleRegister");

            if (model.AccountType != "Individual" &&
                model.AccountType != "Student" &&
                model.AccountType != "Business")
            {
                ModelState.AddModelError(
                    "AccountType",
                    "Choose a valid account type.");
            }

            if (model.AccountType == "Business" &&
                string.IsNullOrWhiteSpace(model.OrganisationName))
            {
                ModelState.AddModelError(
                    "OrganisationName",
                    "Enter your organisation name.");
            }

            if (!ModelState.IsValid)
                return View(model);

            var selectedPlan = await db.HostingPlans
                .FirstOrDefaultAsync(p =>
                    p.HostingPlanId == model.SelectedPlanId &&
                    p.IsActive);

            if (selectedPlan == null)
            {
                ModelState.AddModelError(
                    "SelectedPlanId",
                    "Choose an available hosting plan.");

                return View(model);
            }

            var starterPlan = await db.HostingPlans
                .Where(p => p.IsActive && p.MonthlyPrice == 0)
                .OrderBy(p => p.DisplayOrder)
                .FirstOrDefaultAsync();

            if (starterPlan == null)
            {
                ModelState.AddModelError("",
                    "The free Starter plan is unavailable.");

                return View(model);
            }

            bool emailExists = await db.Customers
                .AnyAsync(c => c.EmailAddress == email);

            if (emailExists)
            {
                ModelState.AddModelError("",
                    "This email address is already registered.");

                return View(model);
            }

            bool googleExists =
                await db.CustomerExternalLogins.AnyAsync(x =>
                    x.Provider == GoogleProvider &&
                    x.ProviderUserId == providerId);

            if (googleExists)
            {
                return LoginError(
                    "This Google account is already registered.");
            }

            DateTime now = DateTime.UtcNow;

            byte[] randomBytes = new byte[32];

            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(randomBytes);
            }

            string randomPassword =
                Convert.ToBase64String(randomBytes);

            var customer = new Customer
            {
                FirstName = model.FirstName.Trim(),
                LastName = model.LastName.Trim(),
                EmailAddress = email,
                PhoneNumber = model.PhoneNumber.Trim(),

                PasswordHash = Crypto.HashPassword(
                    randomPassword),

                AccountType = model.AccountType,

                OrganisationName =
                    model.AccountType == "Individual"
                        ? null
                        : model.OrganisationName?.Trim(),

                IsActive = true,
                IsEmailVerified = false,
                CreatedAt = now,
                HasLocalPassword = false,

                TermsAcceptedDate = now,
                TermsVersion = TermsVersion
            };

            var starterSubscription = new Subscription
            {
                Customer = customer,
                HostingPlanId = starterPlan.HostingPlanId,
                Status = SubscriptionStatus.Active,
                StartDate = now,
                CreatedAt = now
            };

            var history = new SubscriptionHistory
            {
                Customer = customer,
                ToPlanId = starterPlan.HostingPlanId,
                ToPlanName = starterPlan.Name,
                Action = "Registered",
                Reason = "Google registration",
                ChangedAt = now
            };

            var googleLogin = new CustomerExternalLogin
            {
                Customer = customer,
                Provider = GoogleProvider,
                ProviderUserId = providerId,
                LinkedAt = now
            };

            bool paidPlan = selectedPlan.MonthlyPrice > 0;

            Invoice invoice = null;
            PaymentTransaction payment = null;
            PaymentAccessToken paymentToken = null;
            Subscription pendingSubscription = null;

            string rawPaymentToken = null;

            if (paidPlan)
            {
                pendingSubscription = new Subscription
                {
                    Customer = customer,
                    HostingPlanId = selectedPlan.HostingPlanId,
                    Status = SubscriptionStatus.Pending,
                    StartDate = now,
                    CreatedAt = now
                };

                invoice = new Invoice
                {
                    Customer = customer,
                    Subscription = pendingSubscription,

                    InvoiceNumber = "TMP-" +
                        Guid.NewGuid().ToString("N")
                            .Substring(0, 20),

                    HostingPlanId = selectedPlan.HostingPlanId,
                    PlanName = selectedPlan.Name,

                    Description = selectedPlan.Name +
                        " plan, monthly subscription",

                    Reason = "Registration",
                    Amount = selectedPlan.MonthlyPrice,
                    Currency = "ZAR",

                    CustomerName = customer.FirstName +
                        " " + customer.LastName,

                    CustomerEmail = email,

                    Status = InvoiceStatus.Unpaid,
                    InvoiceDate = now,
                    DueDate = now.AddDays(7),
                    CreatedAt = now
                };

                payment = new PaymentTransaction
                {
                    Customer = customer,
                    Invoice = invoice,

                    Reference = "CHP" +
                        Guid.NewGuid().ToString("N"),

                    Provider = "Paystack",
                    Amount = invoice.Amount,
                    Currency = invoice.Currency,

                    Status =
                        PaymentTransactionStatus.Initialized,

                    InitializedAt = now,
                    CreatedAt = now
                };

                rawPaymentToken =
                    VerificationTokenService.GenerateToken();

                paymentToken = new PaymentAccessToken
                {
                    Invoice = invoice,

                    TokenHash =
                        VerificationTokenService.HashToken(
                            rawPaymentToken),

                    CreatedAt = now,
                    ExpiresAt = now.AddMinutes(30)
                };
            }

            using (var transaction =
                db.Database.BeginTransaction())
            {
                try
                {
                    db.Customers.Add(customer);
                    db.Subscriptions.Add(starterSubscription);
                    db.SubscriptionHistories.Add(history);
                    db.CustomerExternalLogins.Add(googleLogin);

                    if (paidPlan)
                    {
                        db.Subscriptions.Add(
                            pendingSubscription);

                        db.Invoices.Add(invoice);
                        db.PaymentTransactions.Add(payment);
                        db.PaymentAccessTokens.Add(paymentToken);
                    }

                    await db.SaveChangesAsync();

                    history.SubscriptionId =
                        starterSubscription.SubscriptionId;

                    if (invoice != null)
                    {
                        invoice.InvoiceNumber =
                            "CH-" + now.Year + "-" +
                            invoice.InvoiceId.ToString("D6");
                    }

                    await db.SaveChangesAsync();

                    transaction.Commit();
                }
                catch (Exception ex)
                {
                    transaction.Rollback();

                    Trace.TraceError(
                        "Google registration failed: " + ex);

                    ModelState.AddModelError("",
                        "Registration could not be completed. " +
                        "Please try again.");

                    return View(model);
                }
            }

            ClearPendingGoogleIdentity();

            Session["RegistrationCustomerId"] =
                customer.CustomerId;

            if (paidPlan)
            {
                Session["RegistrationPaymentToken"] =
                    rawPaymentToken;
            }
            else
            {
                Session.Remove("RegistrationPaymentToken");
            }

            try
            {
                var otpService = new EmailOtpService(db);

                string code = await otpService
                    .CreateOtpAsync(customer.CustomerId);

                await new EmailService()
                    .SendVerificationOtpAsync(
                        customer.EmailAddress,
                        customer.FirstName,
                        code);

                TempData["OtpEmailStatus"] =
                    "A verification code has been sent " +
                    "to your email.";
            }
            catch (Exception ex)
            {
                Trace.TraceError(
                    "Google registration OTP failed: " + ex);

                TempData["OtpEmailStatus"] =
                    "Your account was created, but the " +
                    "verification email could not be sent. " +
                    "Please request another code.";
            }

            return RedirectToAction(
                "VerifyOtp", "CustomerAccount");
        }

        // ==========================================
        // HELPERS
        // ==========================================

        private async Task PopulatePlansAsync()
        {
            ViewBag.Plans = await db.HostingPlans
                .Where(p => p.IsActive)
                .OrderBy(p => p.DisplayOrder)
                .ToListAsync();
        }

        private bool HasPendingGoogleIdentity()
        {
            string id =
                Session["GooglePendingId"] as string;

            string email =
                Session["GooglePendingEmail"] as string;

            object timestamp =
                Session["GooglePendingAt"];

            if (string.IsNullOrWhiteSpace(id) ||
                string.IsNullOrWhiteSpace(email) ||
                !(timestamp is DateTime))
            {
                return false;
            }

            DateTime createdAt = (DateTime)timestamp;
            TimeSpan elapsed =
                DateTime.UtcNow - createdAt;

            return elapsed >= TimeSpan.Zero &&
                   elapsed <= TimeSpan.FromMinutes(10);
        }

        private void ClearPendingGoogleIdentity()
        {
            Session.Remove("GooglePendingId");
            Session.Remove("GooglePendingEmail");
            Session.Remove("GooglePendingName");
            Session.Remove("GooglePendingAt");
        }

        private ActionResult LoginError(string message)
        {
            TempData["LoginError"] = message;

            return RedirectToAction(
                "Login", "CustomerAccount");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                db.Dispose();

            base.Dispose(disposing);
        }
    }
}
