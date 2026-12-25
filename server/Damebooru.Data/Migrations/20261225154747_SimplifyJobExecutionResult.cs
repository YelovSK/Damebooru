using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations;

/// <inheritdoc />
public partial class _20261225154747_SimplifyJobExecutionResult : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "FinalText",
            table: "JobExecutions",
            newName: "Result");

        migrationBuilder.Sql("UPDATE JobExecutions SET Result = ErrorMessage WHERE ErrorMessage IS NOT NULL;");

        migrationBuilder.DropColumn(
            name: "ActivityText",
            table: "JobExecutions");

        migrationBuilder.DropColumn(
            name: "ErrorMessage",
            table: "JobExecutions");

        migrationBuilder.DropColumn(
            name: "ProgressCurrent",
            table: "JobExecutions");

        migrationBuilder.DropColumn(
            name: "ProgressTotal",
            table: "JobExecutions");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "Result",
            table: "JobExecutions",
            newName: "FinalText");

        migrationBuilder.AddColumn<string>(
            name: "ActivityText",
            table: "JobExecutions",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ErrorMessage",
            table: "JobExecutions",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ProgressCurrent",
            table: "JobExecutions",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ProgressTotal",
            table: "JobExecutions",
            type: "INTEGER",
            nullable: true);
    }
}
