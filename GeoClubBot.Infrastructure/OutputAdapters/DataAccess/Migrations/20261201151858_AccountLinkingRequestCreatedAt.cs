using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261201151858_AccountLinkingRequestCreatedAt : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Requests that already exist count from the deploy (#546); the default is only for them.
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CreatedAt",
            table: "GeoGuessrAccountLinkingRequests",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");

        migrationBuilder.AlterColumn<DateTimeOffset>(
            name: "CreatedAt",
            table: "GeoGuessrAccountLinkingRequests",
            type: "timestamp with time zone",
            nullable: false,
            oldClrType: typeof(DateTimeOffset),
            oldType: "timestamp with time zone",
            oldDefaultValueSql: "now()");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "CreatedAt",
            table: "GeoGuessrAccountLinkingRequests");
    }
}
