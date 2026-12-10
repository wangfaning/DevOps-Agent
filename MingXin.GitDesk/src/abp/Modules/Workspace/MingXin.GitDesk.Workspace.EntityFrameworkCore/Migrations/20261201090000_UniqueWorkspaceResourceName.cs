using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MingXin.GitDesk.Workspace.EntityFrameworkCore.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(WorkspaceDbContext))]
    [Migration("20261201090000_UniqueWorkspaceResourceName")]
    public partial class UniqueWorkspaceResourceName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkspaceResources_WorkspaceId_Name",
                table: "WorkspaceResources");

            migrationBuilder.CreateIndex(
                name: "IX_WorkspaceResources_WorkspaceId_Name_Unique",
                table: "WorkspaceResources",
                columns: new[] { "WorkspaceId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkspaceResources_WorkspaceId_Name_Unique",
                table: "WorkspaceResources");

            migrationBuilder.CreateIndex(
                name: "IX_WorkspaceResources_WorkspaceId_Name",
                table: "WorkspaceResources",
                columns: new[] { "WorkspaceId", "Name" });
        }
    }
}
