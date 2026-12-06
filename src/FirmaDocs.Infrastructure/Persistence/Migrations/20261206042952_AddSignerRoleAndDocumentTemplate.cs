using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FirmaDocs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSignerRoleAndDocumentTemplate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "role",
                table: "signers",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "template_id",
                table: "documents",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "role",
                table: "signers");

            migrationBuilder.DropColumn(
                name: "template_id",
                table: "documents");
        }
    }
}
