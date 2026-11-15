using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CloudHub.Models
{
    // A short-lived link that lets a customer pay one invoice before they have
    // verified their email and logged in. Same pattern as EmailVerificationToken:
    // only the hash is stored, and the link works once.
    [Table("PaymentAccessTokens")]
    public class PaymentAccessToken
    {
        [Key]
        public int PaymentAccessTokenId { get; set; }

        public int InvoiceId { get; set; }

        [Required]
        [StringLength(64)]
        [Index("IX_PaymentAccessToken_Hash")]
        public string TokenHash { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime ExpiresAt { get; set; }

        public DateTime? UsedAt { get; set; }

        [ForeignKey("InvoiceId")]
        public virtual Invoice Invoice { get; set; }
    }
}