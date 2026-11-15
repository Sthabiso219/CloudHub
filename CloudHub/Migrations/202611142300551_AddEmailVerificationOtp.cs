namespace CloudHub.Migrations
{
    using System;
    using System.Data.Entity.Migrations;
    
    public partial class AddEmailVerificationOtp : DbMigration
    {
        public override void Up()
        {
            CreateTable(
                "dbo.EmailVerificationOtps",
                c => new
                    {
                        EmailVerificationOtpId = c.Int(nullable: false, identity: true),
                        CustomerId = c.Int(nullable: false),
                        CodeHash = c.String(nullable: false, maxLength: 64),
                        CreatedAt = c.DateTime(nullable: false),
                        ExpiresAt = c.DateTime(nullable: false),
                        UsedAt = c.DateTime(),
                        FailedAttempts = c.Int(nullable: false),
                    })
                .PrimaryKey(t => t.EmailVerificationOtpId)
                .ForeignKey("dbo.Customers", t => t.CustomerId, cascadeDelete: true)
                .Index(t => t.CustomerId, name: "IX_EmailOtp_Customer");
            
        }
        
        public override void Down()
        {
            DropForeignKey("dbo.EmailVerificationOtps", "CustomerId", "dbo.Customers");
            DropIndex("dbo.EmailVerificationOtps", "IX_EmailOtp_Customer");
            DropTable("dbo.EmailVerificationOtps");
        }
    }
}
