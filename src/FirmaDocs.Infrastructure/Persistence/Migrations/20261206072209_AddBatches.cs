using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FirmaDocs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "document_id",
                table: "outbox_messages",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "batch_id",
                table: "outbox_messages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "batch_id",
                table: "documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "batches",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_count = table.Column<int>(type: "integer", nullable: false),
                    invalid_count = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_batches", x => x.id);
                    table.ForeignKey(
                        name: "fk_batches_clients_client_id",
                        column: x => x.client_id,
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_batch_id",
                table: "outbox_messages",
                column: "batch_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_outbox_messages_document_or_batch",
                table: "outbox_messages",
                sql: "(document_id IS NULL) <> (batch_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_documents_batch_id",
                table: "documents",
                column: "batch_id");

            migrationBuilder.CreateIndex(
                name: "ix_batches_client_id_created_at_id",
                table: "batches",
                columns: new[] { "client_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_batches_created_at",
                table: "batches",
                column: "created_at",
                filter: "finished_at IS NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_documents_batches_batch_id",
                table: "documents",
                column: "batch_id",
                principalTable: "batches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_outbox_messages_batches_batch_id",
                table: "outbox_messages",
                column: "batch_id",
                principalTable: "batches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_documents_batches_batch_id",
                table: "documents");

            migrationBuilder.DropForeignKey(
                name: "fk_outbox_messages_batches_batch_id",
                table: "outbox_messages");

            migrationBuilder.DropTable(
                name: "batches");

            migrationBuilder.DropIndex(
                name: "ix_outbox_messages_batch_id",
                table: "outbox_messages");

            migrationBuilder.DropCheckConstraint(
                name: "ck_outbox_messages_document_or_batch",
                table: "outbox_messages");

            migrationBuilder.DropIndex(
                name: "ix_documents_batch_id",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "batch_id",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "batch_id",
                table: "documents");

            migrationBuilder.AlterColumn<Guid>(
                name: "document_id",
                table: "outbox_messages",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
