using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FirmaDocs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DocumentManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_signers_document_id_position",
                table: "signers");

            migrationBuilder.DropIndex(
                name: "ix_documents_client_id_created_at",
                table: "documents");

            migrationBuilder.AddColumn<Guid>(
                name: "replaced_by_id",
                table: "signers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "deleted_at",
                table: "documents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_signers_document_id_position",
                table: "signers",
                columns: new[] { "document_id", "position" },
                unique: true,
                filter: "status <> 'Replaced'");

            migrationBuilder.CreateIndex(
                name: "ix_signers_email",
                table: "signers",
                column: "email");

            migrationBuilder.CreateIndex(
                name: "ix_signers_rut",
                table: "signers",
                column: "rut");

            migrationBuilder.CreateIndex(
                name: "ix_documents_client_id_created_at_id",
                table: "documents",
                columns: new[] { "client_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_documents_created_at_id",
                table: "documents",
                columns: new[] { "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_documents_expires_at",
                table: "documents",
                column: "expires_at",
                filter: "status IN ('Received', 'InProgress') AND expires_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_signers_document_id_position",
                table: "signers");

            migrationBuilder.DropIndex(
                name: "ix_signers_email",
                table: "signers");

            migrationBuilder.DropIndex(
                name: "ix_signers_rut",
                table: "signers");

            migrationBuilder.DropIndex(
                name: "ix_documents_client_id_created_at_id",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "ix_documents_created_at_id",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "ix_documents_expires_at",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "replaced_by_id",
                table: "signers");

            migrationBuilder.DropColumn(
                name: "deleted_at",
                table: "documents");

            migrationBuilder.CreateIndex(
                name: "ix_signers_document_id_position",
                table: "signers",
                columns: new[] { "document_id", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_documents_client_id_created_at",
                table: "documents",
                columns: new[] { "client_id", "created_at" });
        }
    }
}
