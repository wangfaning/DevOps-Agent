using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MingXin.GitDesk.Workspace.EntityFrameworkCore.Migrations
{
    /// <inheritdoc />
    public partial class ResourceTags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkspaceResourceTags",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ResourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkspaceResourceTags", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkspaceResourceTags_WorkspaceResources_ResourceId",
                        column: x => x.ResourceId,
                        principalTable: "WorkspaceResources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkspaceResourceTags_ResourceId",
                table: "WorkspaceResourceTags",
                column: "ResourceId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkspaceResourceTags_ResourceId_Name_Unique",
                table: "WorkspaceResourceTags",
                columns: new[] { "ResourceId", "Name" },
                unique: true);

            // 旧列 TagsJson（["a","b"] 形式）逐条展开到新表，避免升级丢标签。
            migrationBuilder.Sql(
                """
                INSERT INTO WorkspaceResourceTags (Id, ResourceId, Name)
                SELECT NEWID(), v.ResourceId, v.Name
                FROM (
                    SELECT DISTINCT r.Id AS ResourceId, LTRIM(RTRIM(tag.[value])) AS Name
                    FROM WorkspaceResources AS r
                    CROSS APPLY OPENJSON(r.TagsJson) AS tag
                    WHERE r.TagsJson IS NOT NULL
                      AND ISJSON(r.TagsJson) = 1
                ) AS v
                WHERE v.Name <> '';
                """);

            migrationBuilder.DropColumn(
                name: "TagsJson",
                table: "WorkspaceResources");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TagsJson",
                table: "WorkspaceResources",
                type: "nvarchar(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE r
                SET TagsJson = (
                    SELECT '[' + STRING_AGG(JSON_QUOTE(t.Name), ',') + ']'
                    FROM WorkspaceResourceTags AS t
                    WHERE t.ResourceId = r.Id
                )
                WHERE EXISTS (SELECT 1 FROM WorkspaceResourceTags AS t WHERE t.ResourceId = r.Id);
                """);

            migrationBuilder.DropTable(
                name: "WorkspaceResourceTags");
        }
    }
}
