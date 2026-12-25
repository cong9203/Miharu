using Microsoft.Data.Sqlite;
using Miharu.Infrastructure;
using SkiaSharp;

namespace Miharu.Infrastructure.Tests;

public sealed class SanityTests
{
    [Fact]
    public void InfrastructureAssembly_IsAccessible()
    {
        Assert.Equal("Miharu.Infrastructure", typeof(InfrastructureAssemblyMarker).Assembly.GetName().Name);
    }

    [Fact]
    public void SkiaSharpAndSqlite_TypesLoadCleanly()
    {
        var imageInfo = new SKImageInfo(64, 64);
        Assert.Equal(64, imageInfo.Width);

        using var connection = new SqliteConnection("Data Source=:memory:");
        Assert.Equal("Data Source=:memory:", connection.ConnectionString);
    }
}
