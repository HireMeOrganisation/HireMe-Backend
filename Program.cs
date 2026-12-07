using DIAutowire.Extensions;
using Hangfire;
using Hangfire.PostgreSql;
using HireMe.Data.Context;
using HireMe.Middlewares;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<IAppDbContext, AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddHangfire(configuration =>
    configuration.UsePostgreSqlStorage(options =>
    {
        options.UseNpgsqlConnection(builder.Configuration.GetConnectionString("HangfireConnection"));
    }));
builder.Services.AddHangfireServer();

builder.Services.AddControllers();
builder.Services.DIAutowire();

builder.Services.AddHttpContextAccessor();

builder.Services.AddSwaggerGen();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwaggerUI();
}

app.MapSwagger();

app.UseHttpsRedirection();

app.UseMiddleware<SecurityMiddleware>();

app.MapControllers();

app.UseHangfireDashboard();

app.UseCors(policyBuilder =>
{
    policyBuilder.AllowAnyOrigin()
        .AllowAnyMethod()
        .AllowAnyHeader();
});

await app.Services.LaunchAutorun();

app.Run();