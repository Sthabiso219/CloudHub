
using System;
using System.Data.Entity;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using CloudHub.Models;

namespace CloudHub.Services
{
    public class EmailOtpService
    {
        private readonly CloudHubDbContext db;

        private const int ExpiryMinutes = 10;
        private const int MaxAttempts = 5;

        public EmailOtpService(CloudHubDbContext context)
        {
            db = context;
        }

        // Generate a cryptographically secure six-digit OTP.
        private static string GenerateCode()
        {
            byte[] bytes = new byte[4];

            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            uint value = BitConverter.ToUInt32(bytes, 0);

            return (value % 1000000)
                .ToString("D6");
        }

        private static string HashCode(string code)
        {
            return VerificationTokenService.HashToken(code);
        }

        // Create a new OTP for an existing customer.
        public async Task<string> CreateOtpAsync(int customerId)
        {
            DateTime now = DateTime.UtcNow;

            var oldCodes = await db.EmailVerificationOtps
                .Where(x => x.CustomerId == customerId &&
                            x.UsedAt == null)
                .ToListAsync();

            foreach (var oldCode in oldCodes)
            {
                oldCode.UsedAt = now;
            }

            string code = GenerateCode();

            var otp = new EmailVerificationOtp
            {
                CustomerId = customerId,
                CodeHash = HashCode(code),
                CreatedAt = now,
                ExpiresAt = now.AddMinutes(ExpiryMinutes),
                FailedAttempts = 0,
                UsedAt = null
            };

            db.EmailVerificationOtps.Add(otp);

            await db.SaveChangesAsync();

            return code;
        }

        // Validate a submitted OTP.
        public async Task<bool> VerifyOtpAsync(
            int customerId,
            string submittedCode)
        {
            if (string.IsNullOrWhiteSpace(submittedCode) ||
                submittedCode.Length != 6 ||
                !submittedCode.All(char.IsDigit))
            {
                return false;
            }

            DateTime now = DateTime.UtcNow;

            var otp = await db.EmailVerificationOtps
                .Where(x => x.CustomerId == customerId &&
                            x.UsedAt == null &&
                            x.ExpiresAt > now)
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefaultAsync();

            if (otp == null)
            {
                return false;
            }

            if (otp.FailedAttempts >= MaxAttempts)
            {
                return false;
            }

            if (otp.CodeHash != HashCode(submittedCode))
            {
                otp.FailedAttempts++;
                await db.SaveChangesAsync();
                return false;
            }

            otp.UsedAt = now;

            var customer = await db.Customers
                .FirstOrDefaultAsync(x =>
                    x.CustomerId == customerId);

            if (customer == null || !customer.IsActive)
            {
                return false;
            }

            customer.IsEmailVerified = true;

            await db.SaveChangesAsync();

            return true;
        }
    }
}
