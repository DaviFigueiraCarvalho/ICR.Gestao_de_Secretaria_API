using ICR.Infra;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ICR.Infrastructure.Migrations
{
    [DbContext(typeof(ConnectionContext))]
    [Migration("20261228170000_AddSearchRank")]
    public class AddSearchRank : Migration
    {
        // Nota de relevância: nome igual > começa com a palavra > tem a palavra > começa uma palavra > trecho > aproximado.
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION icr_rank(haystack text, needle text) RETURNS double precision
                LANGUAGE sql STABLE PARALLEL SAFE
                AS $$
                    SELECT CASE
                               WHEN h = n THEN 5
                               WHEN strpos(h || ' ', n || ' ') = 1 THEN 4
                               WHEN strpos(' ' || h || ' ', ' ' || n || ' ') > 0 THEN 3
                               WHEN strpos(' ' || h, ' ' || n) > 0 THEN 2
                               WHEN strpos(h, n) > 0 THEN 1
                               ELSE 0
                           END + word_similarity(n, h) * 0.9
                    FROM (SELECT immutable_unaccent(lower(coalesce(haystack, ''))) AS h,
                                 immutable_unaccent(lower(needle)) AS n) AS t
                $$;
                """);

        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS icr_rank(text, text);");
    }
}
