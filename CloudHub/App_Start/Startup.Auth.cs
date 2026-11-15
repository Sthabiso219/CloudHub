
using System;
using System.Configuration;
using Microsoft.Owin;
using Microsoft.Owin.Security;
using Microsoft.Owin.Security.Cookies;
using Microsoft.Owin.Security.Google;
using Owin;

namespace CloudHub
{
    public partial class Startup
    {
        public void ConfigureAuth(IAppBuilder app)
        {
            const string externalCookie = "ExternalCookie";

            // =========================================
            // 1. TEMPORARY EXTERNAL LOGIN COOKIE
            // =========================================
            // Passive mode prevents the temporary
            // Google identity from automatically
            // replacing CloudHub's Forms identity.

            app.UseCookieAuthentication(
                new CookieAuthenticationOptions
                {
                    AuthenticationType = externalCookie,

                    AuthenticationMode =
                        AuthenticationMode.Passive,

                    CookieName = "CloudHub.ExternalAuth",

                    CookieHttpOnly = true,

                    CookieSecure = CookieSecureOption.Always,

                    ExpireTimeSpan = TimeSpan.FromMinutes(10),

                    SlidingExpiration = false,

                    //LoginPath = null
                });

            // =========================================
            // 2. GOOGLE CREDENTIALS
            // =========================================

            string googleClientId =
                Environment.GetEnvironmentVariable(
                    "CLOUDHUB_GOOGLE_CLIENT_ID");

            string googleClientSecret =
                Environment.GetEnvironmentVariable(
                    "CLOUDHUB_GOOGLE_CLIENT_SECRET");

            // Optional local configuration fallback.
            if (string.IsNullOrWhiteSpace(googleClientId))
            {
                googleClientId =
                    ConfigurationManager.AppSettings[
                        "GoogleClientId"];
            }

            if (string.IsNullOrWhiteSpace(googleClientSecret))
            {
                googleClientSecret =
                    ConfigurationManager.AppSettings[
                        "GoogleClientSecret"];
            }

            // =========================================
            // 3. VALIDATE GOOGLE CONFIGURATION
            // =========================================

            if (string.IsNullOrWhiteSpace(googleClientId))
            {
                throw new ConfigurationErrorsException(
                    "Google OAuth Client ID is missing.");
            }

            if (string.IsNullOrWhiteSpace(googleClientSecret))
            {
                throw new ConfigurationErrorsException(
                    "Google OAuth Client Secret is missing.");
            }

            // =========================================
            // 4. GOOGLE AUTHENTICATION
            // =========================================

            app.UseGoogleAuthentication(
                new GoogleOAuth2AuthenticationOptions
                {
                    AuthenticationType = "Google",

                    ClientId = googleClientId,

                    ClientSecret = googleClientSecret,

                    SignInAsAuthenticationType =
                        externalCookie,

                    CallbackPath =
                        new PathString("/signin-google")
                });
        }
    }
}
