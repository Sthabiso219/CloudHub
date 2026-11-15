namespace CloudHub.Migrations
{
    using System;
    using System.Data.Entity.Migrations;
    
    public partial class AddInvoicesAndPayments : DbMigration
    {
        public override void Up()
        {
            CreateTable(
                "dbo.Invoices",
                c => new
                    {
                        InvoiceId = c.Int(nullable: false, identity: true),
                        InvoiceNumber = c.String(nullable: false, maxLength: 30),
                        CustomerId = c.Int(nullable: false),
                        SubscriptionId = c.Int(nullable: false),
                        HostingPlanId = c.Int(nullable: false),
                        PlanName = c.String(nullable: false, maxLength: 50),
                        Description = c.String(nullable: false, maxLength: 200),
                        Reason = c.String(maxLength: 50),
                        Amount = c.Decimal(nullable: false, precision: 18, scale: 2),
                        Currency = c.String(nullable: false, maxLength: 3),
                        CustomerName = c.String(nullable: false, maxLength: 100),
                        CustomerEmail = c.String(nullable: false, maxLength: 150),
                        Status = c.Int(nullable: false),
                        InvoiceDate = c.DateTime(nullable: false),
                        DueDate = c.DateTime(nullable: false),
                        PaidAt = c.DateTime(),
                        CreatedAt = c.DateTime(nullable: false),
                        RowVersion = c.Binary(nullable: false, fixedLength: true, timestamp: true, storeType: "rowversion"),
                    })
                .PrimaryKey(t => t.InvoiceId)
                .ForeignKey("dbo.Customers", t => t.CustomerId)
                .ForeignKey("dbo.Subscriptions", t => t.SubscriptionId)
                .Index(t => t.InvoiceNumber, unique: true, name: "IX_Invoice_Number")
                .Index(t => t.CustomerId)
                .Index(t => t.SubscriptionId);
            
            CreateTable(
                "dbo.PaymentTransactions",
                c => new
                    {
                        PaymentTransactionId = c.Int(nullable: false, identity: true),
                        InvoiceId = c.Int(nullable: false),
                        CustomerId = c.Int(nullable: false),
                        Reference = c.String(nullable: false, maxLength: 100),
                        Provider = c.String(nullable: false, maxLength: 30),
                        Amount = c.Decimal(nullable: false, precision: 18, scale: 2),
                        Currency = c.String(nullable: false, maxLength: 3),
                        Status = c.Int(nullable: false),
                        PaymentMethod = c.String(maxLength: 30),
                        GatewayResponse = c.String(maxLength: 200),
                        GatewayTransactionId = c.String(maxLength: 50),
                        InitializedAt = c.DateTime(nullable: false),
                        PaidAt = c.DateTime(),
                        VerifiedAt = c.DateTime(),
                        CreatedAt = c.DateTime(nullable: false),
                        RowVersion = c.Binary(nullable: false, fixedLength: true, timestamp: true, storeType: "rowversion"),
                    })
                .PrimaryKey(t => t.PaymentTransactionId)
                .ForeignKey("dbo.Customers", t => t.CustomerId)
                .ForeignKey("dbo.Invoices", t => t.InvoiceId)
                .Index(t => t.InvoiceId)
                .Index(t => t.CustomerId)
                .Index(t => t.Reference, unique: true, name: "IX_PaymentTransaction_Reference");
            
            CreateTable(
                "dbo.PaymentAccessTokens",
                c => new
                    {
                        PaymentAccessTokenId = c.Int(nullable: false, identity: true),
                        InvoiceId = c.Int(nullable: false),
                        TokenHash = c.String(nullable: false, maxLength: 64),
                        CreatedAt = c.DateTime(nullable: false),
                        ExpiresAt = c.DateTime(nullable: false),
                        UsedAt = c.DateTime(),
                    })
                .PrimaryKey(t => t.PaymentAccessTokenId)
                .ForeignKey("dbo.Invoices", t => t.InvoiceId)
                .Index(t => t.InvoiceId)
                .Index(t => t.TokenHash, name: "IX_PaymentAccessToken_Hash");
            
            CreateTable(
                "dbo.PaymentWebhookEvents",
                c => new
                    {
                        PaymentWebhookEventId = c.Int(nullable: false, identity: true),
                        EventKey = c.String(nullable: false, maxLength: 150),
                        EventType = c.String(nullable: false, maxLength: 50),
                        Reference = c.String(maxLength: 100),
                        Outcome = c.String(nullable: false, maxLength: 20),
                        Note = c.String(maxLength: 200),
                        ReceivedAt = c.DateTime(nullable: false),
                        ProcessedAt = c.DateTime(),
                    })
                .PrimaryKey(t => t.PaymentWebhookEventId)
                .Index(t => t.EventKey, unique: true, name: "IX_PaymentWebhookEvent_EventKey");
            
            AddColumn("dbo.Subscriptions", "ScheduledHostingPlanId", c => c.Int());
            AddColumn("dbo.Subscriptions", "CancelAtPeriodEnd", c => c.Boolean(nullable: false));
            AddColumn("dbo.Subscriptions", "CancelledAt", c => c.DateTime());
            AddColumn("dbo.SubscriptionHistories", "SubscriptionId", c => c.Int());
            AddColumn("dbo.SubscriptionHistories", "Action", c => c.String(maxLength: 30));
        }
        
        public override void Down()
        {
            DropForeignKey("dbo.PaymentAccessTokens", "InvoiceId", "dbo.Invoices");
            DropForeignKey("dbo.Invoices", "SubscriptionId", "dbo.Subscriptions");
            DropForeignKey("dbo.PaymentTransactions", "InvoiceId", "dbo.Invoices");
            DropForeignKey("dbo.PaymentTransactions", "CustomerId", "dbo.Customers");
            DropForeignKey("dbo.Invoices", "CustomerId", "dbo.Customers");
            DropIndex("dbo.PaymentWebhookEvents", "IX_PaymentWebhookEvent_EventKey");
            DropIndex("dbo.PaymentAccessTokens", "IX_PaymentAccessToken_Hash");
            DropIndex("dbo.PaymentAccessTokens", new[] { "InvoiceId" });
            DropIndex("dbo.PaymentTransactions", "IX_PaymentTransaction_Reference");
            DropIndex("dbo.PaymentTransactions", new[] { "CustomerId" });
            DropIndex("dbo.PaymentTransactions", new[] { "InvoiceId" });
            DropIndex("dbo.Invoices", new[] { "SubscriptionId" });
            DropIndex("dbo.Invoices", new[] { "CustomerId" });
            DropIndex("dbo.Invoices", "IX_Invoice_Number");
            DropColumn("dbo.SubscriptionHistories", "Action");
            DropColumn("dbo.SubscriptionHistories", "SubscriptionId");
            DropColumn("dbo.Subscriptions", "CancelledAt");
            DropColumn("dbo.Subscriptions", "CancelAtPeriodEnd");
            DropColumn("dbo.Subscriptions", "ScheduledHostingPlanId");
            DropTable("dbo.PaymentWebhookEvents");
            DropTable("dbo.PaymentAccessTokens");
            DropTable("dbo.PaymentTransactions");
            DropTable("dbo.Invoices");
        }
    }
}
