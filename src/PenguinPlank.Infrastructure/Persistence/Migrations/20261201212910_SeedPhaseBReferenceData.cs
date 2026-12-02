using Microsoft.EntityFrameworkCore.Migrations;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Seeds the Phase B reference data (Workshop Location, default Quarantine Location, and the
    /// default board Workflow_Template) through the reviewed migration deployment step.
    /// Data-only: no schema change and no demonstration stock or sales.
    /// </summary>
    public partial class SeedPhaseBReferenceData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(PhaseBReferenceData.BuildSeedSql());
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: the seeded rows are editable reference data that later
            // records may reference, so reverting must not delete them.
        }
    }
}
