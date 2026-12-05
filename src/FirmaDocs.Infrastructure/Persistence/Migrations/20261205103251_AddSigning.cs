using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FirmaDocs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSigning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "rejection_reason",
                table: "signers",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "signature_applied_at",
                table: "signers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "signature_receipt",
                table: "signers",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "signed_at",
                table: "signers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "signer_id",
                table: "outbox_messages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "signed_file_id",
                table: "documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "signed_file_length",
                table: "documents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "signed_file_sha256",
                table: "documents",
                type: "character(64)",
                fixedLength: true,
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "rejection_reason",
                table: "signers");

            migrationBuilder.DropColumn(
                name: "signature_applied_at",
                table: "signers");

            migrationBuilder.DropColumn(
                name: "signature_receipt",
                table: "signers");

            migrationBuilder.DropColumn(
                name: "signed_at",
                table: "signers");

            migrationBuilder.DropColumn(
                name: "signer_id",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "signed_file_id",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "signed_file_length",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "signed_file_sha256",
                table: "documents");
        }
    }
}
