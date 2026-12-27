using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class PersonalProductByArticle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE PersonalRulesByArticle (
                    ManufacturerId TEXT NOT NULL,
                    OrderNumber TEXT NOT NULL,
                    Type INTEGER NULL,
                    CONSTRAINT PK_PersonalProductRules PRIMARY KEY (ManufacturerId, OrderNumber)
                );

                INSERT INTO PersonalRulesByArticle (ManufacturerId, OrderNumber, Type)
                SELECT ManufacturerId, OrderNumber,
                       CASE WHEN COUNT(Type) = COUNT(*) AND MIN(Type) = MAX(Type) THEN MIN(Type) END
                FROM PersonalProductRules
                GROUP BY ManufacturerId, OrderNumber;

                DROP TABLE PersonalProductRules;
                ALTER TABLE PersonalRulesByArticle RENAME TO PersonalProductRules;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new System.NotSupportedException("Merged product variants cannot be reconstructed.");
    }
}
