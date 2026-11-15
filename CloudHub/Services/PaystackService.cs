using System;
using System.Configuration;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CloudHub.Services
{
    public class PaystackService
    {
        private const string BaseUrl = "https://api.paystack.co/";
        private readonly string secretKey;

        public PaystackService()
        {
            secretKey = Environment.GetEnvironmentVariable("PAYSTACK_SECRET_KEY");
            if (string.IsNullOrWhiteSpace(secretKey))
                throw new ConfigurationErrorsException("Paystack secret key is not configured.");
            if (!secretKey.StartsWith("sk_test_", StringComparison.Ordinal))
                throw new ConfigurationErrorsException("A Paystack test secret key is required.");
        }

        private HttpClient CreateClient()
        {
            var client = new HttpClient
            {
                BaseAddress = new Uri(BaseUrl),
                Timeout = TimeSpan.FromSeconds(30)
            };
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", secretKey);
            client.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
            return client;
        }

        // Backward-compatible overload for other CloudHub callers.
        public Task<string> InitializeAsync(string email, decimal amount,
            string currency, string reference, string callbackUrl)
        {
            return InitializeAsync(email, amount, currency, reference, callbackUrl, null);
        }

        public async Task<string> InitializeAsync(string email, decimal amount,
            string currency, string reference, string callbackUrl, string method)
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(reference))
                throw new ArgumentException("Email and reference are required.");
            if (currency != "ZAR" || amount <= 0 || decimal.Round(amount, 2) != amount)
                throw new ArgumentException("Invalid payment details.");
            if (method != null && method != "card" && method != "eft")
                throw new ArgumentException("Unsupported payment channel.");
            long cents = checked((long)(amount * 100m));
            var payload = new JObject
            {
                ["email"] = email,
                ["amount"] = cents,
                ["currency"] = currency,
                ["reference"] = reference,
                ["callback_url"] = callbackUrl
            };
            if (method != null) payload["channels"] = new JArray(method);
            using (var client = CreateClient())
            using (var content = new StringContent(payload.ToString(Formatting.None),
                Encoding.UTF8, "application/json"))
            using (var response = await client.PostAsync("transaction/initialize", content))
            {
                string body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException("Paystack checkout initialization HTTP " +
                        (int)response.StatusCode + ": " + SafeGatewayMessage(body));
                JObject result = JObject.Parse(body);
                if (result.Value<bool>("status") != true)
                    throw new InvalidOperationException("Paystack initialization: " + SafeGatewayMessage(body));
                JObject data = result["data"] as JObject;
                if (data == null || data.Value<string>("reference") != reference)
                    throw new InvalidOperationException("Unexpected Paystack reference.");
                string url = data.Value<string>("authorization_url");
                Uri checkout;
                if (!Uri.TryCreate(url, UriKind.Absolute, out checkout) ||
                    checkout.Scheme != Uri.UriSchemeHttps ||
                    checkout.Host != "checkout.paystack.com")
                    throw new InvalidOperationException("Invalid Paystack checkout URL.");
                return url;
            }
        }

        private static string SafeGatewayMessage(string body)
        {
            try { return JObject.Parse(body).Value<string>("message") ?? "Gateway error"; }
            catch { return "Gateway error"; }
        }

        public async Task<JObject> VerifyAsync(string reference)
        {
            if (string.IsNullOrWhiteSpace(reference))
                throw new ArgumentException("Payment reference is required.");
            using (var client = CreateClient())
            using (var response = await client.GetAsync("transaction/verify/" +
                Uri.EscapeDataString(reference)))
            {
                string body = await response.Content.ReadAsStringAsync();
                response.EnsureSuccessStatusCode();
                JObject result = JObject.Parse(body);
                if (result.Value<bool>("status") != true || result["data"] == null)
                    throw new InvalidOperationException("Paystack verification request failed.");
                return result;
            }
        }
    }
}
