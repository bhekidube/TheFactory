using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Swashbuckle.AspNetCore;
using Swashbuckle.AspNetCore.SwaggerGen;
using Azure.Core;
using Azure.Identity;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using System.Security.Claims;
using System.Text;
using TheFactory.Services;

var builder = WebApplication.CreateBuilder(args);
var azureCredential = CreateAzureCredential(builder.Environment.IsDevelopment());

// Use builder.Configuration directly for config access
var configuration = builder.Configuration;

// Add Key Vault
builder.Host.ConfigureAppConfiguration((context, config) =>
{
    var builtConfig = config.Build();
    var keyVaultUrl = builtConfig["KeyVaultUrl"];
    var loadKeyVaultInDevelopment = builtConfig.GetValue<bool>("LoadKeyVaultInDevelopment");
    var shouldLoadKeyVault = !context.HostingEnvironment.IsDevelopment() || loadKeyVaultInDevelopment;

    if (!string.IsNullOrEmpty(keyVaultUrl) && shouldLoadKeyVault)
    {
        config.AddAzureKeyVault(new Uri(keyVaultUrl), azureCredential);
    }
});

// Add services to the container.
builder.Services.AddControllers();
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                if (builder.Environment.IsDevelopment() &&
                    context.Principal?.Identity is ClaimsIdentity identity &&
                    !identity.HasClaim(identity.RoleClaimType, "SystemAdmin"))
                {
                    // TODO: Dev-only: allow locally authenticated users to access admin workflows.
                    identity.AddClaim(new Claim(identity.RoleClaimType, "SystemAdmin"));
                }

                return Task.CompletedTask;
            }
        };
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = configuration["Jwt:Issuer"] ?? "hambaonline",
            ValidateAudience = true,
            ValidAudience = configuration["Jwt:Audience"] ?? "hambaonline-client",
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = configuration["Jwt:SigningKey"] is { Length: > 0 } signingKey
                ? new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey))
                : null,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddMemoryCache();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<TokenCredential>(azureCredential);
builder.Services.AddScoped<SqlConnectionFactory>();
builder.Services.AddDbContext<AppDbContext>((serviceProvider, options) =>
    options.UseSqlServer(serviceProvider.GetRequiredService<SqlConnectionFactory>().CreateConnection()));
builder.Services.AddScoped<SqlConnectionService>();
builder.Services.AddScoped<ILearnerService, LearnerService>();
builder.Services.AddScoped<IStaffService, StaffService>();
builder.Services.AddScoped<IFinanceService, FinanceService>();
builder.Services.AddScoped<IPasswordResetService, PasswordResetService>();
builder.Services.AddScoped<IScheduleSettingsService, ScheduleSettingsService>();
builder.Services.AddScoped<IPastTripService, PastTripService>();
builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<IPdfGeneratorService, PdfGeneratorService>();
builder.Services.AddSingleton<IAuthTokenService, AuthTokenService>();
builder.Services.AddHostedService<TripHistoryArchiveService>();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins(
            "https://localhost:44411",// local dev
            "http://localhost:44411",           // local dev        
            "https://www.hambaonline.com",       // production frontend
            "https://hambaonline.com",           // (optional, non-www)
            "https://newdomain.com",             // new Angular app domain
            "http://newdomain.com",               // (optional, non-https)
            "http://localhost:4200", // local Angular dev
            "https://localhost:4201",
            "http://localhost:4201" // newdomain Angular dev
        )
        .AllowAnyHeader()
        .AllowAnyMethod();
    });
});

// Use the PORT environment variable if set (Azure best practice)
var port = Environment.GetEnvironmentVariable("PORT") ?? "8080";
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseCors(); // <-- Move here
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
// Optionally remove Swagger from production if not needed

app.MapControllerRoute(
    name: "default",
    pattern: "{controller}/{action=Index}/{id?}");

app.MapFallbackToFile("index.html");

app.Run();

static TokenCredential CreateAzureCredential(bool isDevelopment)
{
    var options = new DefaultAzureCredentialOptions();

    if (OperatingSystem.IsMacOS())
    {
        options.ExcludeVisualStudioCredential = true;
        options.ExcludeVisualStudioCodeCredential = true;
    }

    if (isDevelopment)
    {
        // Local dev should not depend on broken CLI/VS Code token providers.
        return new InteractiveBrowserCredential(new InteractiveBrowserCredentialOptions
        {
            RedirectUri = new Uri("http://localhost")
        });
    }

    return new DefaultAzureCredential(options);
}
