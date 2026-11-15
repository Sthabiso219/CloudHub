
using CloudHub.Models;
using Microsoft.Owin.Security;
using System;
using System.Data.Entity;
using System.Data.SqlClient;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using System.Web;
using System.Web.Mvc;

namespace CloudHub.Controllers
{
    [Authorize]
    public class ConnectedAccountsController : Controller
    {
        private readonly CloudHubDbContext db =
            new CloudHubDbContext();

        private const string GoogleProvider = "Google";
        private const string ExternalCookie = "ExternalCookie";

        private IAuthenticationManager Authentication
        {
            get
            {
                return HttpContext
                    .GetOwinContext()
                    .Authentication;
            }
        }

        // ==========================================
        // CONNECT GOOGLE
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> ConnectGoogle()
        {
            var customer = await GetCurrentCustomerAsync();

            if (customer == null ||
                !customer.IsActive ||
                !customer.IsEmailVerified)
            {
                return RedirectToAction(
                    "Login", "CustomerAccount");
            }

            bool alreadyConnected =
                await db.CustomerExternalLogins
                    .AnyAsync(x =>
                        x.CustomerId == customer.CustomerId &&
                        x.Provider == GoogleProvider);

            if (alreadyConnected)
            {
                TempData["ConnectedAccountsMessage"] =
                    "Google is already connected.";

                return RedirectToAction(
                    "Profile", "CustomerDashboard");
            }

            string nonce = Guid.NewGuid().ToString("N");

            Session["GoogleLinkCustomerId"] =
                customer.CustomerId;

            Session["GoogleLinkNonce"] = nonce;

            Session["GoogleLinkStartedAt"] =
                DateTime.UtcNow;

            string callback = Url.Action(
                "GoogleLinkCallback",
                "ConnectedAccounts",
                new { state = nonce },
                Request.Url.Scheme);

            Authentication.Challenge(
                new AuthenticationProperties
                {
                    RedirectUri = callback
                },
                GoogleProvider);

            return new HttpUnauthorizedResult();
        }

        // ==========================================
        // GOOGLE LINK CALLBACK
        // ==========================================

        [HttpGet]
        public async Task<ActionResult> GoogleLinkCallback(
            string state)
        {
            int? customerId =
                Session["GoogleLinkCustomerId"] as int?;

            string expectedState =
                Session["GoogleLinkNonce"] as string;

            object started =
                Session["GoogleLinkStartedAt"];

            ClearLinkSession();

            if (!customerId.HasValue ||
                string.IsNullOrWhiteSpace(expectedState) ||
                !string.Equals(
                    state,
                    expectedState,
                    StringComparison.Ordinal) ||
                !(started is DateTime))
            {
                return LinkError(
                    "The Google connection request is invalid.");
            }

            DateTime startedAt = (DateTime)started;

            TimeSpan elapsed =
                DateTime.UtcNow - startedAt;

            if (elapsed < TimeSpan.Zero ||
                elapsed > TimeSpan.FromMinutes(10))
            {
                return LinkError(
                    "The Google connection request has expired.");
            }

            var customer = await GetCurrentCustomerAsync();

            if (customer == null ||
                customer.CustomerId != customerId.Value ||
                !customer.IsActive ||
                !customer.IsEmailVerified)
            {
                return LinkError(
                    "Your CloudHub session is no longer valid.");
            }

            var ticket = await Authentication
                .AuthenticateAsync(ExternalCookie);

            if (ticket == null ||
                ticket.Identity == null ||
                !ticket.Identity.IsAuthenticated)
            {
                return LinkError(
                    "Google authentication was unsuccessful.");
            }

            var identity = ticket.Identity;

            var idClaim =
                identity.FindFirst(ClaimTypes.NameIdentifier);

            var emailClaim =
                identity.FindFirst(ClaimTypes.Email);

            Authentication.SignOut(ExternalCookie);

            if (idClaim == null ||
                string.IsNullOrWhiteSpace(idClaim.Value) ||
                emailClaim == null ||
                string.IsNullOrWhiteSpace(emailClaim.Value))
            {
                return LinkError(
                    "Google did not return the required details.");
            }

            string googleId = idClaim.Value;

            string googleEmail =
                emailClaim.Value.Trim().ToLowerInvariant();

            // First version: only link a Google identity
            // with the same email as the CloudHub account.
            if (!string.Equals(
                googleEmail,
                customer.EmailAddress.Trim().ToLowerInvariant(),
                StringComparison.Ordinal))
            {
                return LinkError(
                    "Your Google email must match your " +
                    "CloudHub account email.");
            }

            bool usedByAnotherCustomer =
                await db.CustomerExternalLogins.AnyAsync(x =>
                    x.Provider == GoogleProvider &&
                    x.ProviderUserId == googleId &&
                    x.CustomerId != customer.CustomerId);

            if (usedByAnotherCustomer)
            {
                return LinkError(
                    "This Google account is already connected " +
                    "to another CloudHub account.");
            }

            bool alreadyLinked =
                await db.CustomerExternalLogins.AnyAsync(x =>
                    x.Provider == GoogleProvider &&
                    x.CustomerId == customer.CustomerId);

            if (alreadyLinked)
            {
                return LinkError(
                    "Your CloudHub account already has " +
                    "a Google account connected.");
            }

            var link = new CustomerExternalLogin
            {
                CustomerId = customer.CustomerId,
                Provider = GoogleProvider,
                ProviderUserId = googleId,
                LinkedAt = DateTime.UtcNow
            };

            db.CustomerExternalLogins.Add(link);

            try
            {
                await db.SaveChangesAsync();
            }
            catch (System.Data.Entity.Infrastructure.DbUpdateException)
            {
                return LinkError(
                    "Google could not be connected. " +
                    "The account may already be linked.");
            }

            TempData["ConnectedAccountsMessage"] =
                "Your Google account has been connected successfully.";

            return RedirectToAction(
                "Profile", "CustomerDashboard");
        }

        // ==========================================
        // HELPERS
        // ==========================================

        private async Task<Customer> GetCurrentCustomerAsync()
        {
            if (User == null ||
                User.Identity == null ||
                !User.Identity.IsAuthenticated)
            {
                return null;
            }

            string email = User.Identity.Name;

            return await db.Customers
                .FirstOrDefaultAsync(c =>
                    c.EmailAddress == email);
        }

        private void ClearLinkSession()
        {
            Session.Remove("GoogleLinkCustomerId");
            Session.Remove("GoogleLinkNonce");
            Session.Remove("GoogleLinkStartedAt");
        }

        private ActionResult LinkError(string message)
        {
            TempData["ConnectedAccountsError"] = message;

            return RedirectToAction(
                "Profile", "CustomerDashboard");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                db.Dispose();

            base.Dispose(disposing);
        }
    }
}
