using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FirmaDocs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddClientWebhook : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "webhook_secret",
                table: "clients",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "webhook_updated_at",
                table: "clients",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "webhook_url",
                table: "clients",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "webhook_secret",
                table: "clients");

            migrationBuilder.DropColumn(
                name: "webhook_updated_at",
                table: "clients");

            migrationBuilder.DropColumn(
                name: "webhook_url",
                table: "clients");
        }
    }
}
