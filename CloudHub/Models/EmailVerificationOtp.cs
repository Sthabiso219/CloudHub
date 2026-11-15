
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CloudHub.Models
{
    public class EmailVerificationOtp
    {
        [Key]
        public int EmailVerificationOtpId { get; set; }

        [Required]
        [Index("IX_EmailOtp_Customer")]
        public int CustomerId { get; set; }

        [Required]
        [StringLength(64)]
        public string CodeHash { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime ExpiresAt { get; set; }

        public DateTime? UsedAt { get; set; }

        public int FailedAttempts { get; set; }

        [ForeignKey("CustomerId")]
        public virtual Customer Customer { get; set; }
    }
}
