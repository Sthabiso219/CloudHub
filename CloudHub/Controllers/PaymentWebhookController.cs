using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Mvc;
using CloudHub.Services;
using Newtonsoft.Json.Linq;

namespace CloudHub.Controllers
{
    [AllowAnonymous]
    public class PaystackWebhookController : Controller
    {
        [HttpPost]
        [ValidateInput(false)]
        public async Task<ActionResult> Index()
        {
            // Paystack signs the EXACT raw request bytes using HMAC-SHA512.
            byte[] body;
            using (var ms = new MemoryStream())
            {
                await Request.InputStream.CopyToAsync(ms);
                if (ms.Length > 1024 * 1024)
                    return new HttpStatusCodeResult(413);
                body = ms.ToArray();
            }

            string signature = Request.Headers["x-paystack-signature"];
            if (!PaystackWebhookSecurity.IsAuthentic(body, signature))
                return new HttpStatusCodeResult(401);

            try
            {
                JObject notification = JObject.Parse(Encoding.UTF8.GetString(body));
                if (notification.Value<string>("event") != "charge.success")
                    return new HttpStatusCodeResult(200);

                JObject data = notification["data"] as JObject;
                string reference = data == null ? null : data.Value<string>("reference");
                if (String.IsNullOrWhiteSpace(reference))
                    return new HttpStatusCodeResult(400);

                // Never trust the webhook's claimed amount or status alone.
                // Independently verify with Paystack before activating.
                ServiceResult result = await new PaystackPaymentProcessor()
                    .ConfirmAsync(reference);

                // Verified-but-void payments are recorded for manual review.
                // Other errors should be logged/alerted for reconciliation.
                if (!result.Succeeded)
                {
                    System.Diagnostics.Trace.TraceWarning(
                        "Paystack reconciliation required for reference {0}: {1}",
                        reference, result.Message);
                }
                return new HttpStatusCodeResult(200);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    "Paystack webhook processing error: {0}", ex.GetType().Name);
                // Non-2xx allows Paystack to retry a transient failure.
                return new HttpStatusCodeResult(503);
            }
        }
    }
}
