using Microsoft.EntityFrameworkCore;

namespace MeetingRoomSchedule.Products
{
    public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
    {
        public DbSet<Product> Products { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Product>(entity =>
            {
                entity.ToTable("Products");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).IsRequired().HasColumnType("uniqueidentifier");
                entity.Property(e => e.Name).IsRequired().HasColumnType("nvarchar(100)");
                entity.Property(e => e.Price).IsRequired().HasColumnType("decimal(18,2)");
            });
        }
    }
}
