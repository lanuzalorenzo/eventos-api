using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EventosApi.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class EstadoDescartado : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_evento_estado",
                schema: "cola",
                table: "evento");

            migrationBuilder.AddCheckConstraint(
                name: "ck_evento_estado",
                schema: "cola",
                table: "evento",
                sql: "estado in ('pendiente', 'reclamado', 'aplicado', 'fallido', 'muerto', 'descartado')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_evento_estado",
                schema: "cola",
                table: "evento");

            migrationBuilder.AddCheckConstraint(
                name: "ck_evento_estado",
                schema: "cola",
                table: "evento",
                sql: "estado in ('pendiente', 'reclamado', 'aplicado', 'fallido', 'muerto')");
        }
    }
}
