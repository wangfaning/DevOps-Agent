using System;
using System.IO;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace MingXin.GitDesk.EntityFrameworkCore;

/* This class is needed for EF Core console commands
 * (like Add-Migration and Update-Database commands) */
public class GitDeskDbContextFactory : IDesignTimeDbContextFactory<GitDeskDbContext>
{
    public GitDeskDbContext CreateDbContext(string[] args)
    {
        var configuration = BuildConfiguration();
        
        GitDeskEfCoreEntityExtensionMappings.Configure();

        var builder = new DbContextOptionsBuilder<GitDeskDbContext>()
            .UseSqlServer(configuration.GetConnectionString("Default"));
        
        return new GitDeskDbContext(builder.Options);
    }

    private static IConfigurationRoot BuildConfiguration()
    {
        var builder = new ConfigurationBuilder()
            .SetBasePath(Path.Combine(Directory.GetCurrentDirectory(), "../MingXin.GitDesk.DbMigrator/"))
            .AddJsonFile("appsettings.json", optional: false)
            .AddEnvironmentVariables();

        return builder.Build();
    }
}
