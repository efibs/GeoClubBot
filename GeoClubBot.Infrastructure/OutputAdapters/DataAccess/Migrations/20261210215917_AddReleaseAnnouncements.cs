using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261210215917_AddReleaseAnnouncements : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ReleaseAnnouncements",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                FromVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ToVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Text = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: true),
                WrittenBy = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Model = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                RequestedByAdmin = table.Column<bool>(type: "boolean", nullable: false),
                FailedAiAttempts = table.Column<int>(type: "integer", nullable: false),
                NextAiAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastError = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DraftedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DraftChannelId = table.Column<decimal>(type: "numeric(20,0)", nullable: true),
                DraftMessageId = table.Column<decimal>(type: "numeric(20,0)", nullable: true),
                PublishedChannelId = table.Column<decimal>(type: "numeric(20,0)", nullable: true),
                PublishedMessageId = table.Column<decimal>(type: "numeric(20,0)", nullable: true),
                DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DecidedByDiscordUserId = table.Column<decimal>(type: "numeric(20,0)", nullable: true),
                ReplacedByVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                LastEditedByDiscordUserId = table.Column<decimal>(type: "numeric(20,0)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReleaseAnnouncements", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ReleaseAnnouncements_ToVersion",
            table: "ReleaseAnnouncements",
            column: "ToVersion");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ReleaseAnnouncements");
    }
}
