namespace CloudHub.Models.ViewModels
{
    public class RegistrationResultViewModel
    {
        public bool IsPaidPlan { get; set; }

        public string PlanName { get; set; }

        public string Reference { get; set; }

        public string InvoiceNumber { get; set; }

        public decimal Amount { get; set; }

        public InvoiceStatus? InvoiceStatus { get; set; }

        public PaymentTransactionStatus? PaymentStatus { get; set; }

        public string Email { get; set; }

        public bool EmailSent { get; set; }

        public string EmailMessage { get; set; }
    }
}