using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DocApproval.DocumentApi.Data;

public sealed class DocumentDbContextFactory : IDesignTimeDbContextFactory<DocumentDbContext>
{
    public DocumentDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__DocumentDb")
            ?? "Host=localhost;Port=5432;Database=document_db;Username=docapproval;Password=docapproval_dev_password";

        var optionsBuilder = new DbContextOptionsBuilder<DocumentDbContext>();
        optionsBuilder.UseNpgsql(connectionString);
        return new DocumentDbContext(optionsBuilder.Options);
    }
}
