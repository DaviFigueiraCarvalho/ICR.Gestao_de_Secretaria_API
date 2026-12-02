using ICR.Infra;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ICR.Infrastructure.Migrations
{
    /// <summary>Garante a coluna Insurance em bancos legados (substitui o ALTER TABLE que rodava no Program.cs).</summary>
    [DbContext(typeof(ConnectionContext))]
    [Migration("20261202120000_EnsureMinisterInsurance")]
    public class EnsureMinisterInsurance : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("ALTER TABLE minister ADD COLUMN IF NOT EXISTS \"Insurance\" boolean NOT NULL DEFAULT false;");

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
