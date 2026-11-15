using System;
using System.Collections.Generic;

namespace CloudHub.Models.ViewModels
{
    public class SubscriptionOverviewViewModel
    {
        public SubscriptionOverviewViewModel()
        {
            UpgradePlans = new List<HostingPlan>();
            DowngradePlans = new List<HostingPlan>();
            BlockedPlans = new Dictionary<int, string>();
        }

        public Subscription Current { get; set; }
        public Subscription Pending { get; set; }
        public Invoice PendingInvoice { get; set; }
        public PaymentTransaction PendingPayment { get; set; }
        public Invoice LatestInvoice { get; set; }
        public HostingPlan ScheduledPlan { get; set; }

        public IList<HostingPlan> UpgradePlans { get; set; }
        public IList<HostingPlan> DowngradePlans { get; set; }

        // Plan id -> why the customer cannot downgrade to it yet
        public Dictionary<int, string> BlockedPlans { get; set; }

        public int ProjectCount { get; set; }
    }

    public class ChangePlanViewModel
    {
        public bool IsUpgrade { get; set; }
        public HostingPlan CurrentPlan { get; set; }
        public HostingPlan TargetPlan { get; set; }
        public DateTime? RenewalDate { get; set; }
        public string Blocked { get; set; }
    }

    public class SubscriptionHistoryViewModel
    {
        public IList<SubscriptionHistory> Items { get; set; }
        public int Page { get; set; }
        public int TotalPages { get; set; }
    }
}