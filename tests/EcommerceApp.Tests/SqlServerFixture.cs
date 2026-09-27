using System.Text.RegularExpressions;
using EcommerceApp.Data;
using EcommerceApp.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace EcommerceApp.Tests;

[CollectionDefinition("SqlServer", DisableParallelization = true)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>;

/// <summary>Uses only a newly generated test database, never application configuration.</summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly string _databaseName = "AlBarakaTests_" + Guid.NewGuid().ToString("N");
    private string _masterConnection = "";
    public string ConnectionString { get; private set; } = "";
    public string? InitialMigration { get; set; }

    public async Task InitializeAsync()
    {
        var master = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("AL_BARAKA_TEST_SQL_MASTER") ??
            @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;Encrypt=false;TrustServerCertificate=true")
        { InitialCatalog = "master", ConnectTimeout = 30 };
        _masterConnection = master.ConnectionString;
        if (!Regex.IsMatch(_databaseName, "^AlBarakaTests_[a-f0-9]{32}$"))
            throw new InvalidOperationException("Unsafe test database name.");
        await using var connection = new SqlConnection(_masterConnection);
        await connection.OpenAsync();
        await using var command = new SqlCommand($"CREATE DATABASE [{_databaseName}]", connection);
        await command.ExecuteNonQueryAsync();
        master.InitialCatalog = _databaseName;
        ConnectionString = master.ConnectionString;
        await using var context = CreateContext();
        if (InitialMigration == null) await context.Database.MigrateAsync();
        else await context.GetService<IMigrator>().MigrateAsync(InitialMigration);
    }

    public AppDbContext CreateContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlServer(ConnectionString, sql => sql.EnableRetryOnFailure()).Options);

    public IDbContextFactory<AppDbContext> Factory => new TestFactory(this);
    private sealed class TestFactory(SqlServerFixture fixture) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => fixture.CreateContext();
    }

    public async Task<ApplicationUser> AddUserAsync()
    {
        await using var context = CreateContext();
        var id = Guid.NewGuid().ToString("N");
        var user = new ApplicationUser
        {
            Id = id, FullName = "Test Customer", UserName = id + "@example.test",
            NormalizedUserName = (id + "@example.test").ToUpperInvariant(),
            Email = id + "@example.test", NormalizedEmail = (id + "@example.test").ToUpperInvariant(),
            EmailConfirmed = true, SecurityStamp = Guid.NewGuid().ToString("N")
        };
        context.Users.Add(user);
        await context.SaveChangesAsync();
        return user;
    }

    public async Task DisposeAsync()
    {
        if (string.IsNullOrEmpty(_masterConnection)) return;
        if (!Regex.IsMatch(_databaseName, "^AlBarakaTests_[a-f0-9]{32}$"))
            throw new InvalidOperationException("Unsafe test database cleanup.");
        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(_masterConnection);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            $"IF DB_ID(N'{_databaseName}') IS NOT NULL BEGIN ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_databaseName}]; END", connection);
        await command.ExecuteNonQueryAsync();
    }
}
