using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FirmaDocs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSignerTokensAndMailbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "token_expires_at",
                table: "signers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "token_hash",
                table: "signers",
                type: "bytea",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "signer_id",
                table: "document_history",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "demo_mailbox",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    signer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    signer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    document_title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    token = table.Column<string>(type: "character varying(47)", maxLength: 47, nullable: false),
                    token_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_demo_mailbox", x => x.id);
                    table.ForeignKey(
                        name: "fk_demo_mailbox_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_signers_token_hash",
                table: "signers",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_document_history_signer_id",
                table: "document_history",
                column: "signer_id");

            migrationBuilder.CreateIndex(
                name: "ix_demo_mailbox_document_id",
                table: "demo_mailbox",
                column: "document_id");

            migrationBuilder.AddForeignKey(
                name: "fk_document_history_signer_signer_id",
                table: "document_history",
                column: "signer_id",
                principalTable: "signers",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_document_history_signer_signer_id",
                table: "document_history");

            migrationBuilder.DropTable(
                name: "demo_mailbox");

            migrationBuilder.DropIndex(
                name: "ix_signers_token_hash",
                table: "signers");

            migrationBuilder.DropIndex(
                name: "ix_document_history_signer_id",
                table: "document_history");

            migrationBuilder.DropColumn(
                name: "token_expires_at",
                table: "signers");

            migrationBuilder.DropColumn(
                name: "token_hash",
                table: "signers");

            migrationBuilder.DropColumn(
                name: "signer_id",
                table: "document_history");
        }
    }
}
