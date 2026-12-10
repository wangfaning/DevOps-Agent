using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MingXin.GitDesk.Workspace.EntityFrameworkCore.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(WorkspaceDbContext))]
    [Migration("20261119031500_UniqueWorkspaceName")]
    public partial class UniqueWorkspaceName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Workspaces_Name",
                table: "Workspaces");

            migrationBuilder.CreateIndex(
                name: "IX_Workspaces_TenantId_Name_Unique",
                table: "Workspaces",
                columns: new[] { "TenantId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Workspaces_TenantId_Name_Unique",
                table: "Workspaces");

            migrationBuilder.CreateIndex(
                name: "IX_Workspaces_Name",
                table: "Workspaces",
                column: "Name");
        }
    }
}
