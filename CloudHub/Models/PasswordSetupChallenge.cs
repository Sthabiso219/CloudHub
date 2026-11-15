
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CloudHub.Models
{
    [Table("PasswordSetupChallenges")]
    public class PasswordSetupChallenge
    {
        [Key]
        public int PasswordSetupChallengeId { get; set; }

        [Index("IX_PasswordSetup_Customer")]
        public int CustomerId { get; set; }

        [Required]
        public string CodeHash { get; set; }

        public DateTime CreatedAtUtc { get; set; }
        public DateTime ExpiresAtUtc { get; set; }

        public int FailedAttempts { get; set; }

        public DateTime? VerifiedAtUtc { get; set; }
        public DateTime? UsedAtUtc { get; set; }

        [ForeignKey("CustomerId")]
        public virtual Customer Customer { get; set; }
    }
}
