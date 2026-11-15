using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CloudHub.Models
{
    public enum InvoiceStatus
    {
        Unpaid = 0,
        Paid = 1,
        Void = 2        // cancelled before payment, for example a replaced upgrade
    }

    // SRS section 11.3. An invoice keeps a snapshot of the plan name, price and
    // customer details, so it never changes when a hosting plan is edited later.
    [Table("Invoices")]
    public class Invoice
    {
        [Key]
        public int InvoiceId { get; set; }

        [Required]
        [StringLength(30)]
        [Index("IX_Invoice_Number", IsUnique = true)]
        public string InvoiceNumber { get; set; }          // e.g. CH-2026-000001

        public int CustomerId { get; set; }

        // The Pending subscription this invoice will activate when it is paid.
        public int SubscriptionId { get; set; }

        // ---- Snapshot taken when the invoice is created ----

        public int HostingPlanId { get; set; }             // plain id, no foreign key

        [Required]
        [StringLength(50)]
        public string PlanName { get; set; }

        [Required]
        [StringLength(200)]
        public string Description { get; set; }            // e.g. "Professional plan, monthly"

        [StringLength(50)]
        public string Reason { get; set; }                 // Registration, Upgrade, Renewal

        public decimal Amount { get; set; }                // in rand, never taken from the browser

        [Required]
        [StringLength(3)]
        public string Currency { get; set; }               // ZAR

        [Required]
        [StringLength(100)]
        public string CustomerName { get; set; }

        [Required]
        [StringLength(150)]
        public string CustomerEmail { get; set; }

        // ---- Status ----

        public InvoiceStatus Status { get; set; }

        public DateTime InvoiceDate { get; set; }

        public DateTime DueDate { get; set; }

        public DateTime? PaidAt { get; set; }

        public DateTime CreatedAt { get; set; }

        // Concurrency guard: if two requests try to mark the same invoice paid,
        // the second one fails instead of overwriting the first.
        [Timestamp]
        public byte[] RowVersion { get; set; }

        [ForeignKey("CustomerId")]
        public virtual Customer Customer { get; set; }

        [ForeignKey("SubscriptionId")]
        public virtual Subscription Subscription { get; set; }

        public virtual System.Collections.Generic.ICollection<PaymentTransaction> Payments { get; set; }

        public Invoice()
        {
            Payments = new System.Collections.Generic.HashSet<PaymentTransaction>();
        }
    }
}