namespace CloudHub.Migrations
{
    using System;
    using System.Data.Entity.Migrations;
    
    public partial class AddPasswordSetupChallenges : DbMigration
    {
        public override void Up()
        {
            CreateTable(
                "dbo.PasswordSetupChallenges",
                c => new
                    {
                        PasswordSetupChallengeId = c.Int(nullable: false, identity: true),
                        CustomerId = c.Int(nullable: false),
                        CodeHash = c.String(nullable: false),
                        CreatedAtUtc = c.DateTime(nullable: false),
                        ExpiresAtUtc = c.DateTime(nullable: false),
                        FailedAttempts = c.Int(nullable: false),
                        VerifiedAtUtc = c.DateTime(),
                        UsedAtUtc = c.DateTime(),
                    })
                .PrimaryKey(t => t.PasswordSetupChallengeId)
                .ForeignKey("dbo.Customers", t => t.CustomerId, cascadeDelete: true)
                .Index(t => t.CustomerId, name: "IX_PasswordSetup_Customer");
            
        }
        
        public override void Down()
        {
            DropForeignKey("dbo.PasswordSetupChallenges", "CustomerId", "dbo.Customers");
            DropIndex("dbo.PasswordSetupChallenges", "IX_PasswordSetup_Customer");
            DropTable("dbo.PasswordSetupChallenges");
        }
    }
}
