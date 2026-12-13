using DIAutowire.Extensions;
using Hangfire;
using Hangfire.PostgreSql;
using HireMe.Data.Context;
using HireMe.Middlewares;
using Microsoft.EntityFrameworkCore;
using RestSharp.Extensions.DependencyInjection;
using RestSharp.Serializers.NewtonsoftJson;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<IAppDbContext, AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddRestClient(
    "Cloudflare",
    options =>
    {
        options.BaseUrl = new Uri(
            builder.Configuration["Turnstile:Url"]
            ?? "https://challenges.cloudflare.com/turnstile/v0/siteverify");
    },
    serialization => serialization.UseNewtonsoftJson());

if (builder.Configuration.GetValue<bool>("Email:Enable"))
{
    builder.Services.AddFluentEmail(builder.Configuration["Email:Address"])
        .AddSmtpSender(builder.Configuration["Email:SmtpServer"],
        builder.Configuration.GetValue<int>("Email:SmtpPort"),
            builder.Configuration["Email:Address"],
            builder.Configuration["Email:Password"]);
}

builder.Services.AddHangfire(configuration =>
    configuration.UsePostgreSqlStorage(options =>
    {
        options.UseNpgsqlConnection(builder.Configuration.GetConnectionString("HangfireConnection"));
    }));
builder.Services.AddHangfireServer();

builder.Services.AddControllers();
builder.Services.AddHttpClient();
builder.Services.DIAutowire();

builder.Services.AddHttpContextAccessor();

builder.Services.AddSwaggerGen();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (builder.Configuration.GetValue<bool>("EnableSwagger"))
{
    app.UseSwaggerUI();
    app.MapSwagger();
}

app.UseHttpsRedirection();

app.UseCors(policyBuilder =>
{
    policyBuilder.AllowAnyOrigin()
        .AllowAnyMethod()
        .AllowAnyHeader();
});

app.UseMiddleware<SecurityMiddleware>();

app.MapControllers();

app.UseHangfireDashboard();

await app.Services.LaunchAutorun();

app.Run();