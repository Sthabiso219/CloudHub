using System;
using System.Security.Cryptography;
using System.Text;

namespace CloudHub.Services
{
    public static class PaystackWebhookSecurity
    {
        public static bool IsAuthentic(byte[] rawBody, string signature)
        {
            if (rawBody == null || String.IsNullOrWhiteSpace(signature) ||
                signature.Length != 128) return false;
            string secret = Environment.GetEnvironmentVariable("PAYSTACK_SECRET_KEY");
            if (String.IsNullOrWhiteSpace(secret)) return false;

            byte[] expected;
            using (var hmac = new HMACSHA512(Encoding.UTF8.GetBytes(secret)))
                expected = hmac.ComputeHash(rawBody);

            byte[] supplied = new byte[64];
            for (int i = 0; i < supplied.Length; i++)
            {
                int hi = Hex(signature[2 * i]);
                int lo = Hex(signature[2 * i + 1]);
                if (hi < 0 || lo < 0) return false;
                supplied[i] = (byte)((hi << 4) | lo);
            }
            int diff = 0;
            for (int i = 0; i < expected.Length; i++)
                diff |= expected[i] ^ supplied[i];
            return diff == 0;
        }

        private static int Hex(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }
    }
}
