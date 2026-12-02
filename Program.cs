using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Amazon.S3;
using Asp.Versioning;
using DotNetEnv;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using SocialMediaAppBackend.Data;
using SocialMediaAppBackend.Extensions;
using SocialMediaAppBackend.Middleware;
using SocialMediaAppBackend.Options;
using SocialMediaAppBackend.Services;
using SocialMediaAppBackend.Services.BackgroundServices;
using SocialMediaAppBackend.Services.HealthChecks;
using SocialMediaAppBackend.Services.Interfaces;

Env.Load();

var builder = WebApplication.CreateBuilder(args);

builder.AddStructuredLogging();

builder.AddDistributedTracing();

builder.AddObservabilityMetrics();

builder.WebHost.ConfigureKestrel(serverOptions =>
{
    serverOptions.AddServerHeader = false;
    serverOptions.Limits.MaxRequestBodySize = 6L * 1024 * 1024;
});

var jwtOptions = builder.Configuration.GetSection("JwtOptions");

string jwtKey = jwtOptions["Key"] ?? (args.Contains("--migrate") ? "placeholder-key-for-migrations-only-32bytes" : string.Empty);
string jwtIssuer = jwtOptions["Issuer"] ?? (args.Contains("--migrate") ? "migration" : string.Empty);
string jwtAudience = jwtOptions["Audience"] ?? (args.Contains("--migrate") ? "migration" : string.Empty);

if (string.IsNullOrWhiteSpace(jwtKey) || string.IsNullOrWhiteSpace(jwtIssuer) || string.IsNullOrWhiteSpace(jwtAudience))
{
    throw new InvalidOperationException("JwtOptions:Key, JwtOptions:Issuer and JwtOptions:Audience must be configured.");
}

string connectionString = builder.Configuration.GetConnectionString("Default")
    ?? builder.Configuration["ConnectionStrings:Default"]
    ?? builder.Configuration["DatabaseOptions:ConnectionString"]
    ?? string.Empty;

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("ConnectionStrings:Default must be configured.");
}

// Add services to the container.

builder.Services.AddControllers();

builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = false;
    options.ReportApiVersions = true;
    options.ApiVersionReader = new UrlSegmentApiVersionReader();
}).AddMvc().AddApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
    options.SubstituteApiVersionInUrl = true;
}).AddOpenApi();

// Automatic model validation ([ApiController]) otherwise returns the default
// ValidationProblemDetails shape. Emit the same { message } body as the
// Result<T> convention so clients parse one error format.
builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        string message = string.Join(" ", context.ModelState
            .SelectMany(entry => entry.Value!.Errors)
            .Select(error => error.ErrorMessage)
            .Where(text => !string.IsNullOrWhiteSpace(text)));

        if (string.IsNullOrEmpty(message))
        {
            message = "Invalid request";
        }

        return new BadRequestObjectResult(new { message });
    };
});
builder.Services
    .AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddDbContextCheck<AppDbContext>("database", tags: ["ready"])
    .AddCheck<BlobStorageHealthCheck>("blobstorage", tags: ["ready"]);

// Services
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IPostsService, PostsService>();
builder.Services.AddScoped<IUsersService, UsersService>();
builder.Services.AddScoped<ILikesService, LikesService>();
builder.Services.AddScoped<ICommentsService, CommentsService>();
builder.Services.AddScoped<ICommentLikesService, CommentLikesService>();
builder.Services.AddScoped<IFollowsService, FollowsService>();
builder.Services.AddScoped<IBlobStorageService, CloudflareR2BlobStorageService>();
builder.Services.AddScoped<IRefreshTokenCleanupService, RefreshTokenCleanupService>();
builder.Services.AddHostedService<ExpiredRefreshTokenCleanupService>();

// S3 / Blob Client
builder.Services.AddSingleton<IAmazonS3>(sp =>
{
    var options = sp.GetRequiredService<IOptions<BlobStorageOptions>>().Value;
    var config = new AmazonS3Config
    {
        ForcePathStyle = options.ForcePathStyle
    };

    if (!string.IsNullOrWhiteSpace(options.ServiceUrl))
    {
        config.ServiceURL = options.ServiceUrl;
    }

    if (!string.IsNullOrWhiteSpace(options.Region))
    {
        config.AuthenticationRegion = options.Region;
    }

    if (string.IsNullOrWhiteSpace(options.ServiceUrl) && !string.IsNullOrWhiteSpace(options.Region))
    {
        config.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(options.Region);
    }

    if (!string.IsNullOrWhiteSpace(options.AccessKey) && !string.IsNullOrWhiteSpace(options.SecretKey))
    {
        var credentials = new Amazon.Runtime.BasicAWSCredentials(options.AccessKey, options.SecretKey);
        return new AmazonS3Client(credentials, config);
    }

    return new AmazonS3Client(config);
});

// Database
// Pooled contexts avoid re-allocating a DbContext per request. Retry-on-failure
// makes transient Npgsql connection failures transparent to callers, and a
// bounded command timeout prevents a stuck query from holding a request open
// indefinitely.
builder.Services.AddDbContextPool<AppDbContext>(options =>
{
    options.UseNpgsql(connectionString, npgsql =>
    {
        npgsql.EnableRetryOnFailure(
            maxRetryCount: 5,
            maxRetryDelay: TimeSpan.FromSeconds(10),
            errorCodesToAdd: null);
        npgsql.CommandTimeout(30);
    });
}, poolSize: 25);

// Options
builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection("JwtOptions"))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<BlobStorageOptions>()
    .Bind(builder.Configuration.GetSection(BlobStorageOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<RateLimitingOptions>()
    .Bind(builder.Configuration.GetSection(RateLimitingOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

// Auth
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ClockSkew = TimeSpan.FromSeconds(30),

            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
        };
    });

// CORS policy
string[]? configuredOrigins = builder.Configuration.GetSection("CorsOptions:AllowedOrigins").Get<string[]>();

string[] allowedOrigins;
if (builder.Environment.IsDevelopment())
{
    allowedOrigins = configuredOrigins is { Length: > 0 }
        ? configuredOrigins
        : ["http://localhost:5173"];
}
else
{
    if (configuredOrigins == null || configuredOrigins.Length == 0)
    {
        throw new InvalidOperationException("CorsOptions:AllowedOrigins must be configured outside of Development.");
    }

    if (configuredOrigins.Any(origin => !origin.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
    {
        throw new InvalidOperationException("CorsOptions:AllowedOrigins must only use HTTPS outside of Development.");
    }

    allowedOrigins = configuredOrigins;
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend",
        policy =>
        {
            policy.WithOrigins(allowedOrigins)
                .WithMethods("GET", "POST", "PATCH", "DELETE", "OPTIONS")
                .WithHeaders("Content-Type", "Authorization", "X-Requested-With", "Accept")
                .WithExposedHeaders("X-Correlation-ID")
                .AllowCredentials()
                .SetPreflightMaxAge(TimeSpan.FromHours(1));
        });
});

builder.Services.AddAuthorization();

// Forwarded headers: the API is only reachable through Caddy (compose) or the
// ingress (k8s), so trust the proxy-supplied forwarding headers outside of local
// development. This keeps the rate limiter and request scheme/host correct
// behind the reverse proxy.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;

    if (!builder.Environment.IsDevelopment())
    {
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    }
});

// Rate limiting
RateLimitingOptions rateLimitingOptions =
    builder.Configuration.GetSection(RateLimitingOptions.SectionName).Get<RateLimitingOptions>()
    ?? new RateLimitingOptions();

int authPermitLimit = rateLimitingOptions.AuthPermitLimit;
int writePermitLimit = rateLimitingOptions.WritePermitLimit;
int uploadPermitLimit = rateLimitingOptions.UploadPermitLimit;

builder.Services.AddRateLimiter(options =>
{
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            context.HttpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString();
        }

        await context.HttpContext.Response.WriteAsJsonAsync(
            new { message = "Too many requests. Please try again later." },
            cancellationToken);
    };

    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = authPermitLimit,
                Window = TimeSpan.FromMinutes(1)
            }));

    options.AddPolicy("write", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = writePermitLimit,
                Window = TimeSpan.FromMinutes(1)
            }));

    options.AddPolicy("upload", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = uploadPermitLimit,
                Window = TimeSpan.FromMinutes(1)
            }));
});

// Swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter: Bearer {your JWT token}"
    });

    c.AddSecurityRequirement(doc => new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecuritySchemeReference("Bearer"),
            new List<string>()
        }
    });
});

var app = builder.Build();

// Must run first so later middleware sees the real client IP.
app.UseForwardedHeaders();

app.UseSecurityHeaders();

app.UseCorrelationId();

app.UseStructuredRequestLogging();

app.UseObservability();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().WithDocumentPerVersion();
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseCors("AllowFrontend");

app.UseRateLimiter();

// Run migrations only when explicitly commanded
if (args.Contains("--migrate") || builder.Configuration.GetValue<bool>("MIGRATIONS_RUN_ON_STARTUP", false))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();

    // Routine maintenance: prune malformed/expired refresh tokens
    db.RefreshTokens.Where(rt => rt.Token.Length != 64).ExecuteDelete();

    if (args.Contains("--migrate"))
    {
        // Exit process immediately with code 0 once migrations are applied
        return;
    }
}

app.UseMiddleware<ExceptionMiddleware>();

app.UseAuthentication();
app.UseAuthorization();

app.UseStaticFiles();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live")
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

app.MapObservabilityEndpoints();

app.MapControllers();

app.Run();

// Exposes the entry point to WebApplicationFactory<Program> in the integration tests.
public partial class Program { }