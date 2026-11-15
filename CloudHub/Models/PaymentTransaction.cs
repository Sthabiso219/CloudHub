using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CloudHub.Models
{
    public enum PaymentTransactionStatus
    {
        Initialized = 0,   // created on our side, customer not sent to Paystack yet
        Pending = 1,       // customer sent to Paystack, result not confirmed
        Successful = 2,    // verified with Paystack, amount and currency match
        Failed = 3,        // Paystack reported a failed payment
        Abandoned = 4      // customer cancelled or never finished
    }

    // One attempt to pay an invoice. A retry creates a new row with a new reference.
    [Table("PaymentTransactions")]
    public class PaymentTransaction
    {
        [Key]
        public int PaymentTransactionId { get; set; }

        public int InvoiceId { get; set; }

        public int CustomerId { get; set; }

        [Required]
        [StringLength(100)]
        [Index("IX_PaymentTransaction_Reference", IsUnique = true)]
        public string Reference { get; set; }              // our unique payment reference

        [Required]
        [StringLength(30)]
        public string Provider { get; set; }               // Paystack

        public decimal Amount { get; set; }                // expected amount, copied from the invoice

        [Required]
        [StringLength(3)]
        public string Currency { get; set; }

        public PaymentTransactionStatus Status { get; set; }

        [StringLength(30)]
        public string PaymentMethod { get; set; }          // card, bank, eft ... from Paystack

        [StringLength(200)]
        public string GatewayResponse { get; set; }        // Paystack's message

        [StringLength(50)]
        public string GatewayTransactionId { get; set; }   // Paystack's own id

        public DateTime InitializedAt { get; set; }

        public DateTime? PaidAt { get; set; }

        public DateTime? VerifiedAt { get; set; }

        public DateTime CreatedAt { get; set; }

        [Timestamp]
        public byte[] RowVersion { get; set; }

        [ForeignKey("InvoiceId")]
        public virtual Invoice Invoice { get; set; }

        [ForeignKey("CustomerId")]
        public virtual Customer Customer { get; set; }
    }
}