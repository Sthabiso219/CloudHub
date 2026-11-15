using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CloudHub.Models
{
    // SRS section 10 statuses.
    public enum SubscriptionStatus
    {
        Pending = 0,
        Active = 1,
        Expired = 2,
        Cancelled = 3,
        Suspended = 4
    }

    [Table("Subscriptions")]
    public class Subscription
    {
        [Key]
        public int SubscriptionId { get; set; }

        public int CustomerId { get; set; }

        public int HostingPlanId { get; set; }

        public SubscriptionStatus Status { get; set; }

        public DateTime StartDate { get; set; }

        public DateTime? RenewalDate { get; set; }       // null for the free plan

        public DateTime? EndDate { get; set; }

        public DateTime CreatedAt { get; set; }

        // ---- Added for UC57 and UC58 ----

        // A downgrade is scheduled for the renewal date. This is the plan the
        // customer will move to then (plain id, no foreign key).
        public int? ScheduledHostingPlanId { get; set; }

        // Cancelling keeps the plan until the paid period ends.
        public bool CancelAtPeriodEnd { get; set; }

        public DateTime? CancelledAt { get; set; }

        [ForeignKey("CustomerId")]
        public virtual Customer Customer { get; set; }

        [ForeignKey("HostingPlanId")]
        public virtual HostingPlan HostingPlan { get; set; }
    }

    // SRS rule: plan changes must be recorded.
    // Plan ids and names are copied here, not linked, so history survives plan edits.
    [Table("SubscriptionHistories")]
    public class SubscriptionHistory
    {
        [Key]
        public int SubscriptionHistoryId { get; set; }

        public int CustomerId { get; set; }

        public int? SubscriptionId { get; set; }          // plain id, no foreign key

        public int? FromPlanId { get; set; }

        [StringLength(50)]
        public string FromPlanName { get; set; }

        public int ToPlanId { get; set; }

        [Required]
        [StringLength(50)]
        public string ToPlanName { get; set; }

        // Registered, Activated, Upgraded, DowngradeScheduled, Downgraded,
        // CancelRequested, Cancelled. Null on rows created before payments.
        [StringLength(30)]
        public string Action { get; set; }

        [StringLength(200)]
        public string Reason { get; set; }

        public DateTime ChangedAt { get; set; }

        [ForeignKey("CustomerId")]
        public virtual Customer Customer { get; set; }
    }
}