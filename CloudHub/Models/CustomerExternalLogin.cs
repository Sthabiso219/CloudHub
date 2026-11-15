
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CloudHub.Models
{
    [Table("CustomerExternalLogins")]
    public class CustomerExternalLogin
    {
        [Key]
        public int CustomerExternalLoginId { get; set; }

        [Required]
        public int CustomerId { get; set; }

        [Required]
        [StringLength(30)]
        [Index("IX_ExternalProviderKey", 1, IsUnique = true)]
        public string Provider { get; set; }

        [Required]
        [StringLength(200)]
        [Index("IX_ExternalProviderKey", 2, IsUnique = true)]
        public string ProviderUserId { get; set; }

        public DateTime LinkedAt { get; set; }

        [ForeignKey("CustomerId")]
        public virtual Customer Customer { get; set; }
    }
}
