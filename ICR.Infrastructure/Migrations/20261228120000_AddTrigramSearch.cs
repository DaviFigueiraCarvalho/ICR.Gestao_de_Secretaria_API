using ICR.Infra;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ICR.Infrastructure.Migrations
{
    [DbContext(typeof(ConnectionContext))]
    [Migration("20261228120000_AddTrigramSearch")]
    public class AddTrigramSearch : Migration
    {
        private static readonly (string Table, string Column)[] Searchable =
        {
            ("members", "Name"), ("church", "Name"), ("cells", "Name"),
            ("families", "Name"), ("federation", "Name"), ("users", "Username")
        };

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE EXTENSION IF NOT EXISTS pg_trgm;
                CREATE EXTENSION IF NOT EXISTS unaccent;

                -- unaccent não é IMMUTABLE; índice exige o wrapper
                CREATE OR REPLACE FUNCTION immutable_unaccent(text) RETURNS text
                LANGUAGE sql IMMUTABLE PARALLEL SAFE STRICT
                AS $$ SELECT public.unaccent('public.unaccent'::regdictionary, $1) $$;

                -- Sem STRICT: assim o planner expande a função na consulta e usa os índices.
                -- Termos com menos de 4 letras só por trecho ("Ana" aproximado traria "André").
                CREATE OR REPLACE FUNCTION icr_search(haystack text, needle text) RETURNS boolean
                LANGUAGE sql STABLE PARALLEL SAFE
                AS $$
                    SELECT immutable_unaccent(lower(haystack)) LIKE
                               '%' || replace(replace(replace(immutable_unaccent(lower(needle)), '\', '\\'), '%', '\%'), '_', '\_') || '%'
                        OR (length(needle) >= 4
                            AND immutable_unaccent(lower(needle)) <% immutable_unaccent(lower(haystack)))
                $$;
                """);

            foreach (var (table, column) in Searchable)
                migrationBuilder.Sql(
                    $"CREATE INDEX IF NOT EXISTS ix_{table}_search_trgm ON {table} USING gin (immutable_unaccent(lower(\"{column}\")) gin_trgm_ops);");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, _) in Searchable)
                migrationBuilder.Sql($"DROP INDEX IF EXISTS ix_{table}_search_trgm;");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS icr_search(text, text); DROP FUNCTION IF EXISTS immutable_unaccent(text);");
        }
    }
}
