using System;
using System.Collections.Generic;
using System.Linq;
using System.Web;
using System.Data.Entity;

namespace CloudHub.Models
{
    public class CloudHubDbContext : DbContext
    {
        public CloudHubDbContext()
            : base("CloudHubConnection")
        {
        }

        public DbSet<Customer> Customers { get; set; }
        public DbSet<EmailVerificationToken> EmailVerificationTokens { get; set; }
        public DbSet<PasswordResetToken> PasswordResetTokens { get; set; }
        public DbSet<HostingPlan> HostingPlans { get; set; }
        public DbSet<Subscription> Subscriptions { get; set; }
        public DbSet<SubscriptionHistory> SubscriptionHistories { get; set; }
        public DbSet<Project> Projects { get; set; }
        public DbSet<Deployment> Deployments { get; set; }

        // Payments (Phase 2)
        public DbSet<Invoice> Invoices { get; set; }
        public DbSet<PaymentTransaction> PaymentTransactions { get; set; }
        public DbSet<PaymentWebhookEvent> PaymentWebhookEvents { get; set; }
        public DbSet<PaymentAccessToken> PaymentAccessTokens { get; set; }
        public DbSet<CustomerExternalLogin> CustomerExternalLogins { get; set; }

        public DbSet<EmailVerificationOtp> EmailVerificationOtps { get; set; }
        public DbSet<PasswordSetupChallenge> PasswordSetupChallenges
        {
            get;
            set;
        }
        protected override void OnModelCreating(DbModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Subscription>()
                .HasRequired(s => s.HostingPlan)
                .WithMany(p => p.Subscriptions)
                .HasForeignKey(s => s.HostingPlanId)
                .WillCascadeOnDelete(false);

            modelBuilder.Entity<Project>()
                .HasRequired(p => p.Customer)
                .WithMany()
                .HasForeignKey(p => p.CustomerId)
                .WillCascadeOnDelete(false);

            modelBuilder.Entity<Deployment>()
                .HasRequired(d => d.Project)
                .WithMany()
                .HasForeignKey(d => d.ProjectId)
                .WillCascadeOnDelete(false);

            // ---- Payments ----
            // Financial records are never deleted automatically. Removing a
            // customer, subscription or invoice must not wipe payment history,
            // and turning cascades off also avoids SQL Server's
            // "multiple cascade paths" error.

            modelBuilder.Entity<Invoice>()
                .HasRequired(i => i.Customer)
                .WithMany()
                .HasForeignKey(i => i.CustomerId)
                .WillCascadeOnDelete(false);

            modelBuilder.Entity<Invoice>()
                .HasRequired(i => i.Subscription)
                .WithMany()
                .HasForeignKey(i => i.SubscriptionId)
                .WillCascadeOnDelete(false);

            modelBuilder.Entity<PaymentTransaction>()
                .HasRequired(t => t.Invoice)
                .WithMany(i => i.Payments)
                .HasForeignKey(t => t.InvoiceId)
                .WillCascadeOnDelete(false);

            modelBuilder.Entity<PaymentTransaction>()
                .HasRequired(t => t.Customer)
                .WithMany()
                .HasForeignKey(t => t.CustomerId)
                .WillCascadeOnDelete(false);

            modelBuilder.Entity<PaymentAccessToken>()
                .HasRequired(t => t.Invoice)
                .WithMany()
                .HasForeignKey(t => t.InvoiceId)
                .WillCascadeOnDelete(false);

            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<CustomerExternalLogin>()
                .HasRequired(x => x.Customer)
                .WithMany()
                .HasForeignKey(x => x.CustomerId)
                .WillCascadeOnDelete(false);

        }
    }
}