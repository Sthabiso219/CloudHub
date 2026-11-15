namespace CloudHub.Migrations
{
    using System;
    using System.Data.Entity.Migrations;
    
    public partial class AddCustomerExternalLogins : DbMigration
    {
        public override void Up()
        {
            CreateTable(
                "dbo.CustomerExternalLogins",
                c => new
                    {
                        CustomerExternalLoginId = c.Int(nullable: false, identity: true),
                        CustomerId = c.Int(nullable: false),
                        Provider = c.String(nullable: false, maxLength: 30),
                        ProviderUserId = c.String(nullable: false, maxLength: 200),
                        LinkedAt = c.DateTime(nullable: false),
                    })
                .PrimaryKey(t => t.CustomerExternalLoginId)
                .ForeignKey("dbo.Customers", t => t.CustomerId)
                .Index(t => t.CustomerId)
                .Index(t => new { t.Provider, t.ProviderUserId }, unique: true, name: "IX_ExternalProviderKey");
            
        }
        
        public override void Down()
        {
            DropForeignKey("dbo.CustomerExternalLogins", "CustomerId", "dbo.Customers");
            DropIndex("dbo.CustomerExternalLogins", "IX_ExternalProviderKey");
            DropIndex("dbo.CustomerExternalLogins", new[] { "CustomerId" });
            DropTable("dbo.CustomerExternalLogins");
        }
    }
}
