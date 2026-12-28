using GameStore.App;
using GameStore.Data;
using GameStore.Entities;
using GameStore.Entities.Enums;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
builder.Services.AddDataProtection();
builder.Services.AddGameStoreApplication();

var connectionString = builder.Configuration.GetConnectionString("Default");
if (!string.IsNullOrWhiteSpace(connectionString))
{
    builder.Services.AddPersistence(builder.Configuration);
}
else
{
    builder.Services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase("GameStore"));
}
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    if (!await db.Set<ProductKey>().AnyAsync())
    {
        var codes = new[]
        {
            "LFXC-TNCS-BPCD", "P3EI-W8UO-9B4K", "FEL3-GUXN-TCCH",
            "YPLV-QK2Z-IUS5", "0K9E-P1FR-BY1U"
        };
        foreach (var code in codes)
        {
            db.Add(new ProductKey
            {
                Sku = "KEY-CS2-PRIME",
                Code = code,
                Status = KeyStatus.Available,
                CreatedAt = DateTime.UtcNow
            });
        }
        await db.SaveChangesAsync();
    }
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthorization();

app.MapControllers();

app.Run();