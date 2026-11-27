using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HospitalManagementSystem.Data;

// Scaffolding migrations needs a provider/model, not a live database or password.
public class ApplicationDbContextFactory : IDesignTimeDbContextFactory<ApplicationDbContext>
{
    public ApplicationDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(DevelopmentDatabaseTarget.DesignConnection).Options;
        return new ApplicationDbContext(options);
    }
}
