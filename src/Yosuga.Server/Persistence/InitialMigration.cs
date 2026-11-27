using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Yosuga.Server.Persistence;

[DbContext(typeof(YosugaDbContext))]
[Migration("20261128000000_InitialSchema")]
internal sealed class InitialMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        using var stream = typeof(InitialMigration).Assembly.GetManifestResourceStream(
            "Yosuga.Persistence.InitialSchema.sql") ??
            throw new InvalidOperationException("Initial schema resource was not found.");
        using var reader = new StreamReader(stream);
        migrationBuilder.Sql(reader.ReadToEnd());
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Database downgrade is not supported.");
}

[DbContext(typeof(YosugaDbContext))]
internal sealed class YosugaModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) =>
        modelBuilder.HasAnnotation("ProductVersion", "10.0.15");
}
