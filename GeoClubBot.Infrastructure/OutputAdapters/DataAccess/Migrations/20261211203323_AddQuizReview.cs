using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261211203323_AddQuizReview : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PictureText",
            table: "AiQuizItems",
            type: "character varying(2048)",
            maxLength: 2048,
            nullable: true);

        migrationBuilder.AddColumn<List<string>>(
            name: "Withheld",
            table: "AiQuizItems",
            type: "text[]",
            nullable: false,
            defaultValueSql: "'{}'::text[]");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ReviewedAtUtc",
            table: "AiQuizItemQuestions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "ReviewedByUserId",
            table: "AiQuizItemQuestions",
            type: "numeric(20,0)",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "PictureText",
            table: "AiQuizItems");

        migrationBuilder.DropColumn(
            name: "Withheld",
            table: "AiQuizItems");

        migrationBuilder.DropColumn(
            name: "ReviewedAtUtc",
            table: "AiQuizItemQuestions");

        migrationBuilder.DropColumn(
            name: "ReviewedByUserId",
            table: "AiQuizItemQuestions");
    }
}
