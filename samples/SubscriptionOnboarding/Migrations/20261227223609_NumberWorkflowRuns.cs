using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Onboarding.Migrations
{
    /// <inheritdoc />
    public partial class NumberWorkflowRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "Number",
                table: "varig_workflow_runs",
                type: "bigint",
                nullable: false,
                defaultValue: 0L)
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

            migrationBuilder.AddColumn<long>(
                name: "NewestRunNumber",
                table: "varig_events",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_varig_workflow_runs_Number",
                table: "varig_workflow_runs",
                column: "Number",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_varig_workflow_runs_Number",
                table: "varig_workflow_runs");

            migrationBuilder.DropColumn(
                name: "Number",
                table: "varig_workflow_runs");

            migrationBuilder.DropColumn(
                name: "NewestRunNumber",
                table: "varig_events");
        }
    }
}
