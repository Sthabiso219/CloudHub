namespace CloudHub.Migrations
{
    using System;
    using System.Data.Entity.Migrations;
    
    public partial class AddCustomerLocalPasswordFlag : DbMigration
    {
        public override void Up()
        {
            AddColumn("dbo.Customers", "HasLocalPassword", c => c.Boolean(nullable: false));
        }
        
        public override void Down()
        {
            DropColumn("dbo.Customers", "HasLocalPassword");
        }
    }
}
