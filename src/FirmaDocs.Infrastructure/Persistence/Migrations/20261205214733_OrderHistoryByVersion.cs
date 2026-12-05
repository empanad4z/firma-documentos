using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FirmaDocs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderHistoryByVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_document_history_document_id_occurred_at",
                table: "document_history");

            // Added empty, numbered and only then required, so a database with history migrates and keeps no default.
            migrationBuilder.AddColumn<int>(
                name: "version",
                table: "document_history",
                type: "integer",
                nullable: true);

            // Each event raised the document's version by one, starting at 1 when it was received, so numbering each
            // document's entries in the order they happened gives back their versions, and the last one is the
            // document's. The only events saved together are a signature and the completion it causes: they share the
            // moment, and the completion goes last.
            migrationBuilder.Sql(
                """
                UPDATE document_history AS entry
                SET version = numbered.version
                FROM (
                    SELECT id, ROW_NUMBER() OVER (
                        PARTITION BY document_id
                        ORDER BY occurred_at, "event" = 'DocumentCompleted', id) AS version
                    FROM document_history
                ) AS numbered
                WHERE entry.id = numbered.id;
                """);

            migrationBuilder.AlterColumn<int>(
                name: "version",
                table: "document_history",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_document_history_document_id_version",
                table: "document_history",
                columns: new[] { "document_id", "version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_document_history_document_id_version",
                table: "document_history");

            migrationBuilder.DropColumn(
                name: "version",
                table: "document_history");

            migrationBuilder.CreateIndex(
                name: "ix_document_history_document_id_occurred_at",
                table: "document_history",
                columns: new[] { "document_id", "occurred_at" });
        }
    }
}
