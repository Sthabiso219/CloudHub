using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CloudHub.Models
{
    // A log of every webhook Paystack sends us. The unique EventKey is what makes
    // webhook handling idempotent: the same event cannot be recorded, and so
    // cannot be processed, twice.
    [Table("PaymentWebhookEvents")]
    public class PaymentWebhookEvent
    {
        [Key]
        public int PaymentWebhookEventId { get; set; }

        [Required]
        [StringLength(150)]
        [Index("IX_PaymentWebhookEvent_EventKey", IsUnique = true)]
        public string EventKey { get; set; }               // event type + reference (+ gateway id)

        [Required]
        [StringLength(50)]
        public string EventType { get; set; }              // e.g. charge.success

        [StringLength(100)]
        public string Reference { get; set; }

        [Required]
        [StringLength(20)]
        public string Outcome { get; set; }                // Received, Processed, Ignored, Failed

        [StringLength(200)]
        public string Note { get; set; }

        public DateTime ReceivedAt { get; set; }

        public DateTime? ProcessedAt { get; set; }
    }
}