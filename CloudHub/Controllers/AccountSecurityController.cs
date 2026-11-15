
using CloudHub.Models;
using CloudHub.Models.ViewModels;
using CloudHub.Services;
using System;
using System.Data;
using System.Data.Entity;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Helpers;
using System.Web.Mvc;

namespace CloudHub.Controllers
{
    [Authorize]
    public class AccountSecurityController : Controller
    {
        private readonly CloudHubDbContext db =
            new CloudHubDbContext();

        private readonly EmailService emailService =
            new EmailService();

        private const int CodeLifetimeMinutes = 10;
        private const int MaxAttempts = 5;
        private const int MaxRequestsPerHour = 5;

        private Task<Customer> GetCustomerAsync()
        {
            string email = User.Identity.Name;

            return db.Customers.FirstOrDefaultAsync(
                x => x.EmailAddress == email &&
                     x.IsActive);
        }

        private Task<PasswordSetupChallenge>
            GetLatestChallengeAsync(int customerId)
        {
            return db.PasswordSetupChallenges
                .Where(x => x.CustomerId == customerId)
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(
                    x => x.PasswordSetupChallengeId)
                .FirstOrDefaultAsync();
        }

        private static string GenerateCode()
        {
            byte[] bytes = new byte[4];
            uint value;

            // Rejection sampling avoids modulo bias.
            const uint limit = 4294000000U;

            using (var rng = RandomNumberGenerator.Create())
            {
                do
                {
                    rng.GetBytes(bytes);
                    value = BitConverter.ToUInt32(bytes, 0);
                }
                while (value >= limit);
            }

            return (value % 1000000).ToString("D6");
        }

        private static bool IsValidPassword(string password)
        {
            return !string.IsNullOrWhiteSpace(password) &&
                   password.Length >= 12 &&
                   password.Length <= 100;
        }

        // ==========================================
        // ACCOUNT SECURITY DASHBOARD
        // ==========================================

        [HttpGet]
        public async Task<ActionResult> Index()
        {
            var customer = await GetCustomerAsync();

            if (customer == null)
                return RedirectToAction(
                    "Login", "CustomerAccount");

            bool googleConnected =
                await db.CustomerExternalLogins.AnyAsync(
                    x => x.CustomerId == customer.CustomerId &&
                         x.Provider == "Google");

            var model = new AccountSecurityViewModel
            {
                EmailAddress = customer.EmailAddress,
                HasLocalPassword = customer.HasLocalPassword,
                IsGoogleConnected = googleConnected,
                GoogleEmail = googleConnected
                    ? customer.EmailAddress
                    : null
            };

            return View(model);
        }

        // ==========================================
        // REQUEST PASSWORD SETUP OTP
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> StartPasswordSetup()
        {
            var customer = await GetCustomerAsync();

            if (customer == null)
                return new HttpStatusCodeResult(401);

            if (!customer.IsEmailVerified ||
                customer.HasLocalPassword)
            {
                return new HttpStatusCodeResult(403);
            }

            DateTime now = DateTime.UtcNow;
            DateTime hourAgo = now.AddHours(-1);

            int requests = await db.PasswordSetupChallenges
                .CountAsync(x =>
                    x.CustomerId == customer.CustomerId &&
                    x.CreatedAtUtc >= hourAgo);

            if (requests >= MaxRequestsPerHour)
            {
                TempData["SecurityError"] =
                    "Too many verification requests. " +
                    "Please try again later.";

                return RedirectToAction("Index");
            }

            var latest = await GetLatestChallengeAsync(
                customer.CustomerId);

            if (latest != null &&
                latest.CreatedAtUtc > now.AddMinutes(-1))
            {
                TempData["SecurityError"] =
                    "Please wait one minute before " +
                    "requesting another code.";

                return RedirectToAction("Index");
            }

            string code = GenerateCode();

            var challenge = new PasswordSetupChallenge
            {
                CustomerId = customer.CustomerId,
                CodeHash = Crypto.HashPassword(code),
                CreatedAtUtc = now,
                ExpiresAtUtc =
                    now.AddMinutes(CodeLifetimeMinutes),
                FailedAttempts = 0
            };

            // Save the new challenge before sending.
            db.PasswordSetupChallenges.Add(challenge);
            await db.SaveChangesAsync();

            try
            {
                await emailService.SendPasswordSetupOtpAsync(
                    customer.EmailAddress,
                    customer.FirstName,
                    code);
            }
            catch (Exception ex)
            {
                Trace.TraceError(
                    "Password setup email failed: " + ex);

                challenge.UsedAtUtc = DateTime.UtcNow;
                await db.SaveChangesAsync();

                TempData["SecurityError"] =
                    "We could not send the verification email. " +
                    "Please try again later.";

                return RedirectToAction("Index");
            }

            TempData["SecuritySuccess"] =
                "A verification code has been sent " +
                "to your registered email.";

            return RedirectToAction("VerifyPasswordSetup");
        }

        // ==========================================
        // VERIFY OTP - GET
        // ==========================================

        [HttpGet]
        public async Task<ActionResult> VerifyPasswordSetup()
        {
            var customer = await GetCustomerAsync();

            if (customer == null)
                return new HttpStatusCodeResult(401);

            if (customer.HasLocalPassword)
                return RedirectToAction("Index");

            var challenge = await GetLatestChallengeAsync(
                customer.CustomerId);

            if (challenge == null ||
                challenge.UsedAtUtc != null ||
                challenge.ExpiresAtUtc <= DateTime.UtcNow ||
                challenge.FailedAttempts >= MaxAttempts)
            {
                TempData["SecurityError"] =
                    "Request a new verification code.";

                return RedirectToAction("Index");
            }

            if (challenge.VerifiedAtUtc != null)
                return RedirectToAction("CreatePassword");

            return View(new VerifyPasswordSetupViewModel());
        }

        // ==========================================
        // VERIFY OTP - POST
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> VerifyPasswordSetup(
            VerifyPasswordSetupViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var customer = await GetCustomerAsync();

            if (customer == null)
                return new HttpStatusCodeResult(401);

            if (!customer.IsEmailVerified ||
                customer.HasLocalPassword)
                return new HttpStatusCodeResult(403);

            using (var transaction =
                db.Database.BeginTransaction(
                    IsolationLevel.Serializable))
            {
                var challenge =
                    await GetLatestChallengeAsync(
                        customer.CustomerId);

                if (challenge == null ||
                    challenge.UsedAtUtc != null ||
                    challenge.ExpiresAtUtc <= DateTime.UtcNow ||
                    challenge.FailedAttempts >= MaxAttempts)
                {
                    transaction.Rollback();

                    ModelState.AddModelError(
                        "",
                        "The verification code has expired " +
                        "or is no longer valid.");

                    return View(model);
                }

                if (challenge.VerifiedAtUtc != null)
                {
                    transaction.Commit();
                    return RedirectToAction("CreatePassword");
                }

                bool valid = Crypto.VerifyHashedPassword(
                    challenge.CodeHash,
                    model.Code);

                if (!valid)
                {
                    challenge.FailedAttempts++;

                    if (challenge.FailedAttempts >= MaxAttempts)
                    {
                        challenge.UsedAtUtc = DateTime.UtcNow;
                    }

                    await db.SaveChangesAsync();
                    transaction.Commit();

                    ModelState.AddModelError(
                        "Code",
                        "Invalid verification code.");

                    return View(model);
                }

                challenge.VerifiedAtUtc = DateTime.UtcNow;
                challenge.ExpiresAtUtc =
                    DateTime.UtcNow.AddMinutes(5);

                await db.SaveChangesAsync();
                transaction.Commit();
            }

            return RedirectToAction("CreatePassword");
        }

        // ==========================================
        // CREATE PASSWORD - GET
        // ==========================================

        [HttpGet]
        public async Task<ActionResult> CreatePassword()
        {
            var customer = await GetCustomerAsync();

            if (customer == null)
                return new HttpStatusCodeResult(401);

            if (customer.HasLocalPassword)
                return RedirectToAction("Index");

            var challenge = await GetLatestChallengeAsync(
                customer.CustomerId);

            if (challenge == null ||
                challenge.VerifiedAtUtc == null ||
                challenge.UsedAtUtc != null ||
                challenge.ExpiresAtUtc <= DateTime.UtcNow)
            {
                TempData["SecurityError"] =
                    "Verify your identity before " +
                    "creating a password.";

                return RedirectToAction("Index");
            }

            return View(new CreatePasswordViewModel());
        }

        // ==========================================
        // CREATE PASSWORD - POST
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> CreatePassword(
            CreatePasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            if (!IsValidPassword(model.NewPassword))
            {
                ModelState.AddModelError(
                    "NewPassword",
                    "Use a password of 12 to 100 characters.");

                return View(model);
            }

            var currentCustomer = await GetCustomerAsync();

            if (currentCustomer == null)
                return new HttpStatusCodeResult(401);

            Customer customer;

            using (var transaction =
                db.Database.BeginTransaction(
                    IsolationLevel.Serializable))
            {
                customer = await db.Customers
                    .FirstOrDefaultAsync(x =>
                        x.CustomerId ==
                            currentCustomer.CustomerId &&
                        x.IsActive);

                if (customer == null ||
                    !customer.IsEmailVerified ||
                    customer.HasLocalPassword)
                {
                    transaction.Rollback();
                    return new HttpStatusCodeResult(403);
                }

                var challenge =
                    await GetLatestChallengeAsync(
                        customer.CustomerId);

                if (challenge == null ||
                    challenge.VerifiedAtUtc == null ||
                    challenge.UsedAtUtc != null ||
                    challenge.ExpiresAtUtc <= DateTime.UtcNow)
                {
                    transaction.Rollback();

                    ModelState.AddModelError(
                        "",
                        "Verification expired. " +
                        "Request a new code.");

                    return View(model);
                }

                customer.PasswordHash =
                    Crypto.HashPassword(model.NewPassword);

                customer.HasLocalPassword = true;

                challenge.UsedAtUtc = DateTime.UtcNow;

                await db.SaveChangesAsync();
                transaction.Commit();
            }

            // Notification failure must not undo
            // an already successful password change.
            try
            {
                await emailService.SendPasswordCreatedNoticeAsync(
                    customer.EmailAddress,
                    customer.FirstName);
            }
            catch (Exception ex)
            {
                Trace.TraceError(
                    "Password notification failed: " + ex);
            }

            TempData["SecuritySuccess"] =
                "Your CloudHub password was created " +
                "successfully. You can now sign in " +
                "using Google or your password.";

            return RedirectToAction("Index");
        }

        // ==========================================
        // CHANGE PASSWORD - GET
        // ==========================================

        [HttpGet]
        public async Task<ActionResult> ChangePassword()
        {
            var customer = await GetCustomerAsync();

            if (customer == null)
                return new HttpStatusCodeResult(401);

            if (!customer.HasLocalPassword)
                return RedirectToAction("Index");

            return View(new ChangePasswordViewModel());
        }

        // ==========================================
        // CHANGE PASSWORD - POST
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> ChangePassword(
            ChangePasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            if (!IsValidPassword(model.NewPassword))
            {
                ModelState.AddModelError(
                    "NewPassword",
                    "Use a password of 12 to 100 characters.");

                return View(model);
            }

            var customer = await GetCustomerAsync();

            if (customer == null ||
                !customer.HasLocalPassword)
            {
                return new HttpStatusCodeResult(403);
            }

            if (!Crypto.VerifyHashedPassword(
                customer.PasswordHash,
                model.CurrentPassword))
            {
                ModelState.AddModelError(
                    "CurrentPassword",
                    "Incorrect current password.");

                return View(model);
            }

            if (Crypto.VerifyHashedPassword(
                customer.PasswordHash,
                model.NewPassword))
            {
                ModelState.AddModelError(
                    "NewPassword",
                    "Choose a different password.");

                return View(model);
            }

            customer.PasswordHash =
                Crypto.HashPassword(model.NewPassword);

            await db.SaveChangesAsync();

            TempData["SecuritySuccess"] =
                "Your password has been changed successfully.";

            return RedirectToAction("Index");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                db.Dispose();

            base.Dispose(disposing);
        }
    }
}
