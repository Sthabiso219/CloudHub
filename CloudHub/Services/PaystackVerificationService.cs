
using System;
using System.Threading.Tasks;
using CloudHub.Models;
using Newtonsoft.Json.Linq;

namespace CloudHub.Services
{
    public class PaystackVerificationService
    {
        private readonly PaystackService paystack;

        public PaystackVerificationService()
        {
            paystack = new PaystackService();
        }

        public async Task<PaystackVerificationResult> VerifyAsync(
            PaymentTransaction payment,
            Invoice invoice)
        {
            if (payment == null || invoice == null)
                return PaystackVerificationResult.Fail(
                    "Payment or invoice not found.");

            if (payment.InvoiceId != invoice.InvoiceId ||
                payment.CustomerId != invoice.CustomerId ||
                payment.Provider != "Paystack")
            {
                return PaystackVerificationResult.Fail(
                    "Payment ownership mismatch.");
            }

            JObject response =
                await paystack.VerifyAsync(payment.Reference);

            JObject data = response["data"] as JObject;

            if (response.Value<bool>("status") != true ||
                data == null)
            {
                return PaystackVerificationResult.Fail(
                    "Paystack verification failed.");
            }

            string status = data.Value<string>("status");
            string reference = data.Value<string>("reference");
            string currency = data.Value<string>("currency");

            long? amount = data.Value<long?>("amount");

            if (status != "success")
                return PaystackVerificationResult.Fail(
                    "Payment is not successful.");

            if (reference != payment.Reference)
                return PaystackVerificationResult.Fail(
                    "Payment reference mismatch.");

            if (currency != invoice.Currency ||
                currency != payment.Currency)
            {
                return PaystackVerificationResult.Fail(
                    "Payment currency mismatch.");
            }

            if (invoice.Amount <= 0 ||
                invoice.Amount != payment.Amount ||
                decimal.Round(invoice.Amount, 2) != invoice.Amount)
            {
                return PaystackVerificationResult.Fail(
                    "Invalid invoice amount.");
            }

            long expectedAmount =
                checked((long)(invoice.Amount * 100m));

            if (!amount.HasValue ||
                amount.Value != expectedAmount)
            {
                return PaystackVerificationResult.Fail(
                    "Payment amount mismatch.");
            }

            return new PaystackVerificationResult
            {
                Succeeded = true,
                Reference = reference,
                GatewayTransactionId =
                    data["id"]?.ToString(),
                PaymentMethod =
                    data.Value<string>("channel"),
                Message = "Payment verified successfully."
            };
        }
    }

    public class PaystackVerificationResult
    {
        public bool Succeeded { get; set; }
        public string Message { get; set; }
        public string Reference { get; set; }
        public string GatewayTransactionId { get; set; }
        public string PaymentMethod { get; set; }

        public static PaystackVerificationResult Fail(
            string message)
        {
            return new PaystackVerificationResult
            {
                Succeeded = false,
                Message = message
            };
        }
    }
}
