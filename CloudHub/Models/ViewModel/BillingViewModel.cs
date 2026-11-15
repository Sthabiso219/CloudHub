using System;
using System.Collections.Generic;
using CloudHub.Models;

namespace CloudHub.Models.ViewModels
{
    public class InvoiceListViewModel
    {
        public IList<Invoice> Items { get; set; }
        public int Page { get; set; }
        public int TotalPages { get; set; }
    }

    public class InvoiceDetailViewModel
    {
        public Invoice Invoice { get; set; }
        public IList<PaymentTransaction> Attempts { get; set; }
    }

    public class PaymentHistoryViewModel
    {
        public IList<PaymentTransaction> Items { get; set; }
        public int Page { get; set; }
        public int TotalPages { get; set; }
    }
}