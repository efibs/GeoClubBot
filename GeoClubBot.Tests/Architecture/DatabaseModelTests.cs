using FluentAssertions;
using Infrastructure.OutputAdapters.DataAccess;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;
using Xunit;

namespace GeoClubBot.Tests.Architecture;

/// <summary>
/// Builds the EF Core model without connecting to a database.
/// </summary>
public sealed class DatabaseModelTests
{
    [Fact]
    public void ListColumns_AreMappedAsPrimitiveCollections()
    {
        // A list mapped with Property() instead of PrimitiveCollection() logs a warning at every start (#692).
        using var db = CreateDbContext(warnings => warnings.Throw(CoreEventId.AccidentalScalarCollection));

        var readModel = () => db.Model;

        readModel.Should().NotThrow();
    }

    [Fact]
    public void Migrations_CoverTheWholeModel()
    {
        using var db = CreateDbContext(_ => { });

        db.Database.HasPendingModelChanges().Should().BeFalse("every model change needs a migration");
    }

    private static GeoClubBotDbContext CreateDbContext(Action<WarningsConfigurationBuilder> configureWarnings) =>
        new(
            new DbContextOptionsBuilder<GeoClubBotDbContext>()
                .UseNpgsql("Host=unused")
                .ConfigureWarnings(configureWarnings)
                .Options,
            Substitute.For<IMediator>());
}
