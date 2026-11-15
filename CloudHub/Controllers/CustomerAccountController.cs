using System.Web;
using System.Web.Mvc;
using System.Web.Security;
using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Data.Entity.Infrastructure;
using System.Data.SqlClient;
using System.Linq;
using System.Net.Mail;
using System.Threading.Tasks;
using System.Web.Helpers;
using CloudHub.Models;
using CloudHub.Models.ViewModels;
using CloudHub.Services;

namespace CloudHub.Controllers
{
    public class CustomerAccountController : Controller
    {
        private readonly CloudHubDbContext db =
            new CloudHubDbContext();

        private readonly EmailService emailService =
            new EmailService();

        // Bump this date whenever the Terms or Privacy Policy change materially.
        private const string CurrentTermsVersion = "2026-11-12";
        private const string PaymentCurrency = "ZAR";

        // ==========================================
        // UC01 - CUSTOMER REGISTRATION
        // ==========================================

        // GET: CustomerAccount/Register?plan=Developer
        [HttpGet]
        [AllowAnonymous]
        public async Task<ActionResult> Register(string plan)
        {
            // Signed-in customers do not need the registration page.
            if (User.Identity.IsAuthenticated)
            {
                return RedirectToAction("Index", "CustomerDashboard");
            }

            var model = new RegisterCustomerViewModel();
            await PopulatePlansAsync(model);

            // The pricing buttons can link here with ?plan=Name to pre-select a plan.
            if (!string.IsNullOrWhiteSpace(plan))
            {
                HostingPlan match = model.AvailablePlans.FirstOrDefault(p =>
                    string.Equals(p.Name, plan, StringComparison.OrdinalIgnoreCase));

                if (match != null)
                {
                    model.SelectedPlanId = match.HostingPlanId;
                }
            }

            return View(model);
        }

        // POST: CustomerAccount/Register
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> Register(
            RegisterCustomerViewModel model)
        {
            // Bot check: real visitors never see or fill the hidden "Website" field.
            if (!string.IsNullOrEmpty(model.Website))
            {
                return RedirectToAction("Register");
            }

            // Rate limit: five attempts per address per hour.
            if (RegistrationSecurity.IsRateLimited(
                "register-ip:" + Request.UserHostAddress, 5, TimeSpan.FromHours(1)))
            {
                ModelState.AddModelError("",
                    "Too many registration attempts. Please try again later.");

                await PopulatePlansAsync(model);
                return View(model);
            }

            // Plans come from the database. The browser only sends an id.
            List<HostingPlan> plans = await db.HostingPlans
                .Where(p => p.IsActive)
                .OrderBy(p => p.DisplayOrder)
                .ToListAsync();

            HostingPlan starterPlan = plans
                .OrderBy(p => p.MonthlyPrice)
                .FirstOrDefault();

            if (starterPlan == null)
            {
                ModelState.AddModelError("",
                    "Registration is temporarily unavailable. Please try again later.");

                await PopulatePlansAsync(model);
                return View(model);
            }

            HostingPlan chosenPlan = plans.FirstOrDefault(
                p => p.HostingPlanId == model.SelectedPlanId);

            if (chosenPlan == null)
            {
                ModelState.AddModelError("SelectedPlanId", "Choose a plan.");
            }

            if (model.AccountType == "Business" &&
                string.IsNullOrWhiteSpace(model.OrganisationName))
            {
                ModelState.AddModelError("OrganisationName",
                    "Enter your organisation name.");
            }

            if (!ModelState.IsValid)
            {
                await PopulatePlansAsync(model);
                return View(model);
            }

            string email = model.EmailAddress.Trim().ToLowerInvariant();
            string phone = RegistrationSecurity.NormalizePhone(model.PhoneNumber.Trim());

            bool emailExists = await db.Customers.AnyAsync(c => c.EmailAddress == email);

            if (emailExists)
            {
                ModelState.AddModelError("EmailAddress",
                    "This email address is already registered.");

                await PopulatePlansAsync(model);
                return View(model);
            }

            string organisation = null;
            if (model.AccountType != "Individual" &&
                !string.IsNullOrWhiteSpace(model.OrganisationName))
            {
                organisation = model.OrganisationName.Trim();
            }

            DateTime now = DateTime.UtcNow;

            // ---- Customer ----
            Customer customer = new Customer
            {
                FirstName = model.FirstName.Trim(),
                LastName = model.LastName.Trim(),
                EmailAddress = email,
                PhoneNumber = phone,
                PasswordHash = Crypto.HashPassword(model.Password),

                AccountType = model.AccountType,
                OrganisationName = organisation,
                PrimaryUse = model.PrimaryUse,
                PreferredTechnology = model.PreferredTechnology,
                PreferredDeploymentMethod = model.PreferredDeploymentMethod,
                MarketingConsent = model.MarketingConsent,
                TermsAcceptedDate = now,
                TermsVersion = CurrentTermsVersion,
                HasLocalPassword = true,


                IsEmailVerified = false,
                IsActive = true,
                CreatedAt = now
            };

            // ---- Starter subscription: every customer starts here, active ----
            db.Subscriptions.Add(new Subscription
            {
                Customer = customer,
                HostingPlanId = starterPlan.HostingPlanId,
                Status = SubscriptionStatus.Active,
                StartDate = now,
                RenewalDate = null,
                CreatedAt = now
            });

            db.SubscriptionHistories.Add(new SubscriptionHistory
            {
                Customer = customer,
                FromPlanId = null,
                ToPlanId = starterPlan.HostingPlanId,
                ToPlanName = starterPlan.Name,
                Action = "Registered",
                Reason = "Registered",
                ChangedAt = now
            });

            // ---- Paid plan: Pending subscription + invoice + payment record ----
            bool wantsPaidPlan = chosenPlan.HostingPlanId != starterPlan.HostingPlanId
                                 && chosenPlan.MonthlyPrice > 0;

            Invoice invoice = null;
            PaymentTransaction payment = null;
            PaymentAccessToken accessToken = null;
            string rawPayToken = null;

            if (wantsPaidPlan)
            {
                // Not active yet. It only becomes active after Paystack confirms payment.
                Subscription pendingSubscription = new Subscription
                {
                    Customer = customer,
                    HostingPlanId = chosenPlan.HostingPlanId,
                    Status = SubscriptionStatus.Pending,
                    StartDate = now,
                    CreatedAt = now
                };
                db.Subscriptions.Add(pendingSubscription);

                invoice = new Invoice
                {
                    Customer = customer,
                    Subscription = pendingSubscription,

                    // Temporary number. It is replaced with the real one after the
                    // first save, when the database has given the invoice its id.
                    InvoiceNumber = "TMP-" + Guid.NewGuid().ToString("N").Substring(0, 20),

                    // Snapshot: later plan edits never change this invoice.
                    HostingPlanId = chosenPlan.HostingPlanId,
                    PlanName = chosenPlan.Name,
                    Description = chosenPlan.Name + " plan, monthly subscription",
                    Reason = "Registration",
                    Amount = chosenPlan.MonthlyPrice,
                    Currency = PaymentCurrency,
                    CustomerName = customer.FirstName + " " + customer.LastName,
                    CustomerEmail = customer.EmailAddress,

                    Status = InvoiceStatus.Unpaid,
                    InvoiceDate = now,
                    DueDate = now.AddDays(7),
                    CreatedAt = now
                };

                payment = new PaymentTransaction
                {
                    Invoice = invoice,
                    Customer = customer,
                    Reference = "CHP" + Guid.NewGuid().ToString("N"),
                    Provider = "Paystack",
                    Amount = invoice.Amount,
                    Currency = invoice.Currency,
                    Status = PaymentTransactionStatus.Initialized,
                    InitializedAt = now,
                    CreatedAt = now
                };

                // Single-use link that lets this customer pay before they can log in.
                rawPayToken = VerificationTokenService.GenerateToken();

                accessToken = new PaymentAccessToken
                {
                    Invoice = invoice,
                    TokenHash = VerificationTokenService.HashToken(rawPayToken),
                    CreatedAt = now,
                    ExpiresAt = now.AddMinutes(30)
                };
            }

            // ---- Email verification token ----
            string rawToken = VerificationTokenService.GenerateToken();

            EmailVerificationToken verificationToken = new EmailVerificationToken
            {
                Customer = customer,
                TokenHash = VerificationTokenService.HashToken(rawToken),
                CreatedAt = now,
                ExpiresAt = now.AddHours(24),
                UsedAt = null
            };

            // ---- Save everything together, or nothing ----
            using (var transaction = db.Database.BeginTransaction())
            {
                try
                {
                    db.Customers.Add(customer);
                    db.EmailVerificationTokens.Add(verificationToken);

                    if (invoice != null)
                    {
                        db.Invoices.Add(invoice);
                        db.PaymentTransactions.Add(payment);
                        db.PaymentAccessTokens.Add(accessToken);
                    }

                    await db.SaveChangesAsync();

                    if (invoice != null)
                    {
                        invoice.InvoiceNumber =
                            "CH-" + now.Year + "-" + invoice.InvoiceId.ToString("D6");

                        await db.SaveChangesAsync();
                    }

                    transaction.Commit();
                }
                catch (DbUpdateException ex)
                {
                    // Leaving the block without Commit rolls everything back.
                    if (IsUniqueViolation(ex))
                    {
                        ModelState.AddModelError("EmailAddress",
                            "This email address is already registered.");
                    }
                    else
                    {
                        ModelState.AddModelError("",
                            "Registration could not be completed. " +
                            "Please check your details and try again.");
                    }

                    await PopulatePlansAsync(model);
                    return View(model);
                }
            }


            // ---- Generate OTP after registration is saved ----
            Session["RegistrationCustomerId"] = customer.CustomerId;

            if (invoice != null)
            {
                Session["RegistrationPaymentToken"] = rawPayToken;
            }
            else
            {
                Session.Remove("RegistrationPaymentToken");
            }

            try
            {
                var otpService = new EmailOtpService(db);

                string otpCode = await otpService.CreateOtpAsync(
                    customer.CustomerId);

                await emailService.SendVerificationOtpAsync(
                    customer.EmailAddress,
                    customer.FirstName,
                    otpCode);

                TempData["OtpEmailStatus"] =
                    "A verification code has been sent to your email.";

                return RedirectToAction("VerifyOtp");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    "Registration OTP delivery failed: " +
                    ex.GetType().Name + ": " + ex.Message);

                TempData["OtpEmailStatus"] =
                    "Your account was created, but we could not " +
                    "send the verification code. Please try again later.";

                return RedirectToAction("VerifyOtp");
            }

        }

        // ==========================================
        // REGISTRATION SUCCESS
        // ==========================================

        // GET: CustomerAccount/RegistrationSuccess?reference=...
        [HttpGet]
        [AllowAnonymous]
        public async Task<ActionResult> RegistrationSuccess(string reference)
        {
            var vm = new RegistrationResultViewModel();

            // The email result is best effort: it only exists right after registering.
            string emailStatus = TempData["EmailStatus"] as string;
            vm.EmailMessage = emailStatus;
            vm.EmailSent = !string.IsNullOrEmpty(emailStatus)
                && emailStatus.Contains("has been sent");
            vm.Email = TempData["RegisteredEmail"] as string;
            vm.PlanName = TempData["PlanName"] as string;

            // Payment status always comes from the database, never from the URL.
            if (!string.IsNullOrWhiteSpace(reference))
            {
                PaymentTransaction payment = await db.PaymentTransactions
                    .Include(p => p.Invoice)
                    .FirstOrDefaultAsync(p => p.Reference == reference);

                if (payment != null)
                {
                    vm.IsPaidPlan = true;
                    vm.Reference = payment.Reference;
                    vm.PlanName = payment.Invoice.PlanName;
                    vm.InvoiceNumber = payment.Invoice.InvoiceNumber;
                    vm.Amount = payment.Invoice.Amount;
                    vm.InvoiceStatus = payment.Invoice.Status;
                    vm.PaymentStatus = payment.Status;
                    vm.Email = payment.Invoice.CustomerEmail;
                }
            }

            return View(vm);
        }

        // ==========================================
        // RESEND SIX-DIGIT VERIFICATION CODE
        // ==========================================
        [HttpGet]
        [AllowAnonymous]
        public ActionResult ResendVerification(string email)
        {
            return View(new ResendVerificationViewModel { EmailAddress = email });
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> ResendVerification(ResendVerificationViewModel model)
        {
            if (model == null || !ModelState.IsValid)
                return View(model);

            if (RegistrationSecurity.IsRateLimited(
                "resend-ip:" + Request.UserHostAddress, 10, TimeSpan.FromHours(1)))
            {
                ModelState.AddModelError("", "Too many requests. Please try again later.");
                return View(model);
            }

            string email = model.EmailAddress.Trim().ToLowerInvariant();
            var customer = await db.Customers.FirstOrDefaultAsync(c =>
                c.EmailAddress == email && c.IsActive && !c.IsEmailVerified);

            // Always display the same response to avoid revealing account existence.
            if (customer != null)
            {
                try
                {
                    // Enforce both the service's 2-minute cooldown and a per-account limit.
                    if (!RegistrationSecurity.IsRateLimited(
                        "otp-resend:" + customer.CustomerId, 5, TimeSpan.FromHours(1)))
                    {
                        var otpService = new EmailOtpService(db);
                        string code = await otpService.CreateOtpAsync(customer.CustomerId);
                        await emailService.SendVerificationOtpAsync(
                            customer.EmailAddress, customer.FirstName, code);
                    }
                }
                catch (InvalidOperationException)
                {
                    // Cooldown: generic confirmation below, do not reveal account state.
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceError("Resend OTP failed: " + ex);
                }
            }

            ViewBag.Sent = true;
            return View(model);
        }

        // ==========================================
        // UC02 - VERIFY EMAIL ADDRESS
        // ==========================================

        // GET: CustomerAccount/VerifyEmail
        [HttpGet]
        [AllowAnonymous]
        public async Task<ActionResult> VerifyEmail(
            string token)
        {
            // Step 1: Validate token input
            if (string.IsNullOrWhiteSpace(token))
            {
                ViewBag.IsSuccess = false;
                ViewBag.Message =
                    "The verification link is invalid.";

                return View();
            }

            // Step 2: Hash received token
            string tokenHash =
                VerificationTokenService.HashToken(
                    token);

            // Step 3: Find token in database
            EmailVerificationToken verification =
                await db.EmailVerificationTokens
                    .Include(v => v.Customer)
                    .FirstOrDefaultAsync(
                        v => v.TokenHash == tokenHash);

            if (verification == null)
            {
                ViewBag.IsSuccess = false;
                ViewBag.Message =
                    "The verification link is invalid.";

                return View();
            }

            // Step 4: Check whether token was used
            if (verification.UsedAt.HasValue)
            {
                ViewBag.IsSuccess = false;
                ViewBag.Message =
                    "This verification link has " +
                    "already been used.";

                return View();
            }

            // Step 5: Check token expiry
            if (verification.ExpiresAt <= DateTime.UtcNow)
            {
                ViewBag.IsSuccess = false;
                ViewBag.Message =
                    "This verification link has expired.";

                return View();
            }

            // Step 6: Check customer account
            if (verification.Customer == null)
            {
                ViewBag.IsSuccess = false;
                ViewBag.Message =
                    "The associated account was not found.";

                return View();
            }

            // Step 7: Check if already verified
            if (verification.Customer.IsEmailVerified)
            {
                ViewBag.IsSuccess = true;
                ViewBag.Message =
                    "Your email address is already verified.";

                return View();
            }

            // Step 8: Update verification status
            verification.Customer.IsEmailVerified = true;

            verification.UsedAt = DateTime.UtcNow;

            // Step 9: Save changes
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                ViewBag.IsSuccess = false;
                ViewBag.Message =
                    "We could not complete verification. " +
                    "Please try again.";

                return View();
            }

            // Step 10: Display success
            ViewBag.IsSuccess = true;
            ViewBag.Message =
                "Your email address has been verified " +
                "successfully. You can now log in.";

            return View();
        }


        // ==========================================
        // UC03 - CUSTOMER LOGIN
        // ==========================================

        // GET: CustomerAccount/Login
        [HttpGet]
        [AllowAnonymous]
        public ActionResult Login(string returnUrl)
        {
            ViewBag.ReturnUrl = returnUrl;
            return View();
        }

        // POST: CustomerAccount/Login
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> Login(
            LoginCustomerViewModel model,
            string returnUrl)
        {
            if (!ModelState.IsValid)
            {
                ViewBag.ReturnUrl = returnUrl;
                return View(model);
            }

            string email = model.EmailAddress
                .Trim()
                .ToLowerInvariant();

            // Find customer using email
            Customer customer = await db.Customers
                .FirstOrDefaultAsync(c => c.EmailAddress == email);

            // Validate credentials
            bool validPassword = false;

            if (customer != null && customer.HasLocalPassword)
            {
                validPassword = Crypto.VerifyHashedPassword(
                    customer.PasswordHash,
                    model.Password);
            }

            if (customer == null || !validPassword)
            {
                ModelState.AddModelError(
                    "",
                    "Invalid email address or password.");

                ViewBag.ReturnUrl = returnUrl;
                return View(model);
            }

            // Check account status
            if (!customer.IsActive)
            {
                ModelState.AddModelError(
                    "",
                    "Your account is inactive. Please contact support.");

                ViewBag.ReturnUrl = returnUrl;
                return View(model);
            }

            // Check email verification
            if (!customer.IsEmailVerified)
            {
                ModelState.AddModelError(
                    "",
                    "Please verify your email address before logging in.");

                // The Login view can show a "Resend verification email" link
                // when this is true.
                ViewBag.ShowResend = true;
                ViewBag.ResendEmail = customer.EmailAddress;
                ViewBag.ReturnUrl = returnUrl;
                return View(model);
            }

            // Create authentication cookie
            FormsAuthentication.SetAuthCookie(
                customer.EmailAddress,
                model.RememberMe);

            // Redirect only to a safe local URL
            if (!string.IsNullOrEmpty(returnUrl)
                && Url.IsLocalUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }

            // Temporary destination until customer dashboard exists
            return RedirectToAction("Index", "CustomerDashboard");
        }


        // ==========================================
        // UC04 - CUSTOMER LOGOUT
        // ==========================================

        // ==========================================
        // UC06 - CUSTOMER PROFILE
        // ==========================================

        // GET: CustomerAccount/Profile
        [HttpGet]
        [Authorize]
        public async Task<ActionResult> Profile()
        {
            string email = User.Identity.Name;

            Customer customer = await db.Customers
                .FirstOrDefaultAsync(c => c.EmailAddress == email);

            if (customer == null || !customer.IsActive)
            {
                FormsAuthentication.SignOut();
                return RedirectToAction("Login");
            }

            bool googleConnected = await db.CustomerExternalLogins.AnyAsync(x =>
     x.CustomerId == customer.CustomerId &&
     x.Provider == "Google");

            CustomerProfileViewModel model = new CustomerProfileViewModel
            {
                CustomerId = customer.CustomerId,
                FirstName = customer.FirstName,
                LastName = customer.LastName,
                EmailAddress = customer.EmailAddress,
                PhoneNumber = customer.PhoneNumber,
                AccountType = customer.AccountType,
                OrganisationName = customer.OrganisationName,
                PrimaryUse = customer.PrimaryUse,
                PreferredTechnology = customer.PreferredTechnology,
                PreferredDeploymentMethod = customer.PreferredDeploymentMethod,
                IsEmailVerified = customer.IsEmailVerified,
                IsActive = customer.IsActive,
                CreatedAt = customer.CreatedAt,
                IsGoogleConnected = googleConnected
            };

            return View(model);
        }


        // POST: CustomerAccount/Profile
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> Profile(
            CustomerProfileViewModel model)
        {
            string email = User.Identity.Name;

            Customer customer = await db.Customers
                .FirstOrDefaultAsync(c => c.EmailAddress == email);

            if (customer == null || !customer.IsActive)
            {
                FormsAuthentication.SignOut();
                return RedirectToAction("Login");
            }

            if (!ModelState.IsValid)
            {
                // Restore read-only properties from the database.
                model.CustomerId = customer.CustomerId;
                model.EmailAddress = customer.EmailAddress;
                model.AccountType = customer.AccountType;
                model.IsEmailVerified = customer.IsEmailVerified;
                model.IsActive = customer.IsActive;
                model.CreatedAt = customer.CreatedAt;

                model.IsGoogleConnected = await db.CustomerExternalLogins.AnyAsync(x =>
                    x.CustomerId == customer.CustomerId &&
                    x.Provider == "Google");

                return View(model);
            }

            // Update editable fields only.
            customer.FirstName = model.FirstName.Trim();
            customer.LastName = model.LastName.Trim();

            customer.PhoneNumber =
                RegistrationSecurity.NormalizePhone(
                    model.PhoneNumber.Trim());

            customer.OrganisationName = customer.AccountType == "Business"
                ? model.OrganisationName?.Trim()
                : customer.OrganisationName;

            customer.PrimaryUse = model.PrimaryUse?.Trim();
            customer.PreferredTechnology = model.PreferredTechnology?.Trim();
            customer.PreferredDeploymentMethod =
                model.PreferredDeploymentMethod?.Trim();

            await db.SaveChangesAsync();

            TempData["ProfileSuccess"] =
                "Your profile has been updated successfully.";

            return RedirectToAction("Profile");
        }

        // POST: CustomerAccount/Logout
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public ActionResult Logout()
        {
            // Step 1: End Forms Authentication
            FormsAuthentication.SignOut();

            // Step 2: Clear session information
            Session.Clear();
            Session.Abandon();

            // Step 3: Expire authentication cookie
            if (Request.Cookies[
                FormsAuthentication.FormsCookieName] != null)
            {
                HttpCookie authCookie = new HttpCookie(
                    FormsAuthentication.FormsCookieName,
                    "");

                authCookie.Expires =
                    DateTime.UtcNow.AddDays(-1);

                authCookie.HttpOnly = true;
                authCookie.Secure = Request.IsSecureConnection;
                authCookie.Path =
                    FormsAuthentication.FormsCookiePath;

                Response.Cookies.Add(authCookie);
            }

            // Step 4: Prevent caching of logout response
            Response.Cache.SetCacheability(
                HttpCacheability.NoCache);

            Response.Cache.SetNoStore();

            // Step 5: Redirect to Login
            return RedirectToAction(
                "Login",
                "CustomerAccount");
        }


        // ==========================================
        // UC05 - FORGOT PASSWORD
        // ==========================================

        // GET: CustomerAccount/ForgotPassword
        [HttpGet]
        [AllowAnonymous]
        public ActionResult ForgotPassword()
        {
            return View();
        }

        // POST: CustomerAccount/ForgotPassword
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> ForgotPassword(
            ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            string email = model.EmailAddress
                .Trim()
                .ToLowerInvariant();

            Customer customer = await db.Customers
                .FirstOrDefaultAsync(c => c.EmailAddress == email);

            // Always show the same confirmation.
            // This prevents revealing registered email addresses.
            if (customer != null && customer.IsActive)
            {
                string token =
                    VerificationTokenService.GenerateToken();

                var resetToken = new PasswordResetToken
                {
                    CustomerId = customer.CustomerId,
                    TokenHash =
                        VerificationTokenService.HashToken(token),
                    CreatedAt = DateTime.UtcNow,
                    ExpiresAt = DateTime.UtcNow.AddMinutes(30),
                    UsedAt = null
                };

                db.PasswordResetTokens.Add(resetToken);
                await db.SaveChangesAsync();

                string resetLink = Url.Action(
                    "ResetPassword",
                    "CustomerAccount",
                    new { token = token },
                    protocol: Request.Url.Scheme);

                try
                {
                    await emailService.SendPasswordResetEmailAsync(
                        customer.EmailAddress,
                        customer.FirstName,
                        resetLink);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceError(
                        "Password reset email failed: " +
                        ex.GetType().Name);

                    // Do not reveal delivery details to the visitor.
                }
            }

            return RedirectToAction("ForgotPasswordConfirmation");
        }

        // GET: CustomerAccount/ForgotPasswordConfirmation
        [HttpGet]
        [AllowAnonymous]
        public ActionResult ForgotPasswordConfirmation()
        {
            return View();
        }


        // ==========================================
        // UC05 - RESET PASSWORD
        // ==========================================

        // GET: CustomerAccount/ResetPassword
        [HttpGet]
        [AllowAnonymous]
        public async Task<ActionResult> ResetPassword(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return View("InvalidResetLink");
            }

            string tokenHash =
                VerificationTokenService.HashToken(token);

            var reset = await db.PasswordResetTokens
                .FirstOrDefaultAsync(t =>
                    t.TokenHash == tokenHash &&
                    t.UsedAt == null &&
                    t.ExpiresAt > DateTime.UtcNow);

            if (reset == null)
            {
                return View("InvalidResetLink");
            }

            return View(new ResetPasswordViewModel
            {
                Token = token
            });
        }

        // POST: CustomerAccount/ResetPassword
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> ResetPassword(
            ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            string tokenHash =
                VerificationTokenService.HashToken(model.Token);

            var reset = await db.PasswordResetTokens
                .Include(t => t.Customer)
                .FirstOrDefaultAsync(t =>
                    t.TokenHash == tokenHash &&
                    t.UsedAt == null &&
                    t.ExpiresAt > DateTime.UtcNow);

            if (reset == null ||
                reset.Customer == null ||
                !reset.Customer.IsActive)
            {
                return View("InvalidResetLink");
            }

            DateTime now = DateTime.UtcNow;

            // Hash the new password
            reset.Customer.PasswordHash =
                Crypto.HashPassword(model.NewPassword);

            // A successful password reset enables local login.
            reset.Customer.HasLocalPassword = true;

            // Invalidate all outstanding reset links
            var outstandingTokens = await db.PasswordResetTokens
                .Where(t =>
                    t.CustomerId == reset.CustomerId &&
                    t.UsedAt == null)
                .ToListAsync();

            foreach (var item in outstandingTokens)
            {
                item.UsedAt = now;
            }

            await db.SaveChangesAsync();

            // Clear authentication cookie if the customer
            // is currently signed in on this browser.
            System.Web.Security.FormsAuthentication.SignOut();

            return RedirectToAction("ResetPasswordConfirmation");
        }

        // GET: CustomerAccount/ResetPasswordConfirmation
        [HttpGet]
        [AllowAnonymous]
        public ActionResult ResetPasswordConfirmation()
        {
            return View();
        }


        // ==========================================
        // HELPERS
        // ==========================================

        // Loads the active plans for the registration page and makes sure
        // one of them is selected (the cheapest, which is the free plan).
        private async Task PopulatePlansAsync(RegisterCustomerViewModel model)
        {
            model.AvailablePlans = await db.HostingPlans
                .Where(p => p.IsActive)
                .OrderBy(p => p.DisplayOrder)
                .ToListAsync();

            bool selectionValid = model.AvailablePlans
                .Any(p => p.HostingPlanId == model.SelectedPlanId);

            if (!selectionValid)
            {
                HostingPlan free = model.AvailablePlans
                    .OrderBy(p => p.MonthlyPrice)
                    .FirstOrDefault();

                model.SelectedPlanId = free != null ? free.HostingPlanId : 0;
            }
        }

        // SQL Server error 2601 or 2627 means a unique index was broken.
        private static bool IsUniqueViolation(Exception ex)
        {
            while (ex != null)
            {
                SqlException sql = ex as SqlException;
                if (sql != null && (sql.Number == 2601 || sql.Number == 2627))
                {
                    return true;
                }
                ex = ex.InnerException;
            }
            return false;
        }

        // ==========================================
        // REGISTRATION SUCCESS (ONE-TIME CONFIRMATION)
        // ==========================================
        [HttpGet]
        [AllowAnonymous]
        public ActionResult RegistrationCompleted()
        {
            Response.Cache.SetCacheability(HttpCacheability.NoCache);
            Response.Cache.SetNoStore();

            string message = TempData["RegistrationComplete"] as string;
            if (string.IsNullOrWhiteSpace(message))
                return RedirectToAction("Login");

            ViewBag.SuccessMessage = message;
            return View();
        }

        // ==========================================
        // INITIAL REGISTRATION: EMAIL OTP VERIFICATION
        // ==========================================
        [HttpGet]
        [AllowAnonymous]
        public async Task<ActionResult> VerifyOtp()
        {
            if (!(Session["RegistrationCustomerId"] is int))
                return RedirectToAction("Register");

            int customerId = (int)Session["RegistrationCustomerId"];
            var customer = await db.Customers.FirstOrDefaultAsync(c =>
                c.CustomerId == customerId && c.IsActive);

            if (customer == null)
            {
                Session.Remove("RegistrationCustomerId");
                Session.Remove("RegistrationPaymentToken");
                return RedirectToAction("Register");
            }

            if (customer.IsEmailVerified)
                return RedirectToAction("Login");

            return View(new VerifyOtpViewModel
            {
                EmailAddress = customer.EmailAddress
            });
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> VerifyOtp(VerifyOtpViewModel model)
        {
            if (!(Session["RegistrationCustomerId"] is int))
                return RedirectToAction("Register");

            int customerId = (int)Session["RegistrationCustomerId"];
            var customer = await db.Customers.FirstOrDefaultAsync(c =>
                c.CustomerId == customerId && c.IsActive);

            if (customer == null)
            {
                Session.Remove("RegistrationCustomerId");
                Session.Remove("RegistrationPaymentToken");
                return RedirectToAction("Register");
            }

            // The session, not a browser-controlled hidden field, identifies
            // the account. The posted email is not used for verification.
            if (model == null)
                model = new VerifyOtpViewModel();

            model.EmailAddress = customer.EmailAddress;
            ModelState.Remove("EmailAddress");

            if (!ModelState.IsValid)
                return View(model);

            if (customer.IsEmailVerified)
                return RedirectToAction("Login");

            try
            {
                var otpService = new EmailOtpService(db);
                bool verified = await otpService.VerifyOtpAsync(customerId, model.Code);

                if (!verified)
                {
                    ModelState.AddModelError("Code",
                        "The code is incorrect, expired or has already been used.");
                    return View(model);
                }

                Session.Remove("RegistrationCustomerId");
                string paymentToken = Session["RegistrationPaymentToken"] as string;
                Session.Remove("RegistrationPaymentToken");

                if (!string.IsNullOrWhiteSpace(paymentToken))
                {
                    Session["CloudHubRegistrationCheckout"] = true;
                    return RedirectToAction("Start", "Payment",
                        new { token = paymentToken });
                }

                // Free registration: send a welcome email only after OTP succeeds.
                // Email failure must not undo the verified account.
                try
                {
                    var starter = await db.Subscriptions
                        .Where(s => s.CustomerId == customer.CustomerId &&
                                    s.Status == SubscriptionStatus.Active)
                        .OrderBy(s => s.CreatedAt)
                        .FirstOrDefaultAsync();
                    var plan = starter == null ? null :
                        await db.HostingPlans.FirstOrDefaultAsync(h =>
                            h.HostingPlanId == starter.HostingPlanId);
                    string loginUrl = Url.Action("Login", "CustomerAccount", null,
                        Request.Url.Scheme);
                    await emailService.SendWelcomeEmailAsync(
                        customer.EmailAddress, customer.FirstName,
                        plan == null ? "Starter" : plan.Name, loginUrl);
                }
                catch (Exception welcomeEx)
                {
                    System.Diagnostics.Trace.TraceError(
                        "Free registration welcome email failed: " + welcomeEx);
                }

                TempData["RegistrationComplete"] =
                    "Your CloudHub account has been registered successfully. " +
                    "Your email address is verified.";
                return RedirectToAction("RegistrationCompleted");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    "CloudHub OTP verification failed: " + ex);
                ModelState.AddModelError("",
                    "We could not verify your email right now. Please try again.");
                return View(model);
            }
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> ResendOtp()
        {
            if (Session["RegistrationCustomerId"] == null)
            {
                return RedirectToAction("Register");
            }

            int customerId =
                (int)Session["RegistrationCustomerId"];

            var customer = await db.Customers
                .FirstOrDefaultAsync(c =>
                    c.CustomerId == customerId &&
                    c.IsActive &&
                    !c.IsEmailVerified);

            if (customer == null)
            {
                return RedirectToAction("Login");
            }

            if (RegistrationSecurity.IsRateLimited(
                "otp-resend:" + customerId,
                5,
                TimeSpan.FromHours(1)))
            {
                TempData["OtpEmailStatus"] =
                    "Too many requests. Please try again later.";

                return RedirectToAction("VerifyOtp");
            }

            try
            {
                var otpService = new EmailOtpService(db);

                string code = await otpService.CreateOtpAsync(
                    customer.CustomerId);

                await emailService.SendVerificationOtpAsync(
                    customer.EmailAddress,
                    customer.FirstName,
                    code);

                TempData["OtpEmailStatus"] =
                    "A new verification code has been sent.";
            }
            catch (InvalidOperationException)
            {
                TempData["OtpEmailStatus"] =
                    "Please wait two minutes before requesting another code.";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    "OTP resend failed: " +
                    ex.GetType().Name + ": " + ex.Message);

                TempData["OtpEmailStatus"] =
                    "We could not send your code right now. Please try again.";
            }

            return RedirectToAction("VerifyOtp");
        }

        [HttpGet]
        [AllowAnonymous]
        public ActionResult ContinueRegistration()
        {
            return View(new ContinueRegistrationViewModel());
        }


        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> ContinueRegistration(
            ContinueRegistrationViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            string email = model.EmailAddress
                .Trim()
                .ToLowerInvariant();

            if (RegistrationSecurity.IsRateLimited(
                "registration-recovery-ip:" + Request.UserHostAddress,
                10,
                TimeSpan.FromHours(1)))
            {
                ModelState.AddModelError(
                    "",
                    "Too many requests. Please try again later.");

                return View(model);
            }

            var customer = await db.Customers
                .FirstOrDefaultAsync(c =>
                    c.EmailAddress == email &&
                    c.IsActive &&
                    !c.IsEmailVerified);

            if (customer != null)
            {
                try
                {
                    var otpService = new EmailOtpService(db);

                    string code = await otpService.CreateOtpAsync(
                        customer.CustomerId);

                    await emailService.SendVerificationOtpAsync(
                        customer.EmailAddress,
                        customer.FirstName,
                        code);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceError(
                        "Recovery OTP failed: " + ex.GetType().Name);
                }
            }

            // Do not disclose whether an account exists.
            return RedirectToAction(
                "ContinueRegistrationConfirmation");
        }

        [HttpGet]
        [AllowAnonymous]
        public ActionResult VerifyRecoveryOtp()
        {
            return View(new VerifyOtpViewModel());
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> VerifyRecoveryOtp(
            VerifyOtpViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            string email = model.EmailAddress
                .Trim()
                .ToLowerInvariant();

            if (RegistrationSecurity.IsRateLimited(
                "otp-recovery-verify:" + Request.UserHostAddress,
                20,
                TimeSpan.FromHours(1)))
            {
                ModelState.AddModelError(
                    "",
                    "Too many attempts. Please try again later.");

                return View(model);
            }

            var customer = await db.Customers
                .FirstOrDefaultAsync(c =>
                    c.EmailAddress == email &&
                    c.IsActive &&
                    !c.IsEmailVerified);

            if (customer == null)
            {
                ModelState.AddModelError(
                    "",
                    "The code is invalid or has expired.");

                return View(model);
            }

            try
            {
                var otpService = new EmailOtpService(db);
                bool verified = await otpService.VerifyOtpAsync(customer.CustomerId, model.Code);

                if (!verified)
                {
                    ModelState.AddModelError("Code", "The code is invalid or has expired.");
                    return View(model);
                }

                TempData["RegistrationComplete"] =
                    "Your email address has been verified successfully. " +
                    "Sign in to continue with CloudHub.";
                return RedirectToAction("RegistrationCompleted");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError("Recovery OTP verification failed: " + ex);
                ModelState.AddModelError("", "We could not verify the code right now. Please try again.");
                return View(model);
            }
        }


        [HttpGet]
        [AllowAnonymous]
        public ActionResult ContinueRegistrationConfirmation()
        {
            return View();
        }



        // ==========================================
        // DISPOSE DATABASE CONTEXT
        // ==========================================

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                db.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}