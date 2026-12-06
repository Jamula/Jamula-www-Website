using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Web;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace JamulaAccelerator.Api;

public sealed class SingleTenantEntraOptions
{
    public const string SectionName = "JamulaAccelerator";

    public Guid TenantId { get; set; }
    public Guid DirectoryTenantId { get; set; }
    public string ClientId { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public string Instance { get; set; } = "https://login.microsoftonline.com/";
    public string AuthenticationScheme { get; set; } = JwtBearerDefaults.AuthenticationScheme;
    public TimeSpan MaxAclStaleness { get; set; } = TimeSpan.FromMinutes(15);

    public void Validate()
    {
        if (TenantId == Guid.Empty)
        {
            throw new InvalidOperationException("Single-tenant customer TenantId must be configured.");
        }
        if (DirectoryTenantId == Guid.Empty)
        {
            throw new InvalidOperationException("Single-tenant Entra DirectoryTenantId must be configured.");
        }
        if (string.IsNullOrWhiteSpace(ClientId))
        {
            throw new InvalidOperationException("Entra ClientId must be configured.");
        }
        if (string.IsNullOrWhiteSpace(Audience))
        {
            throw new InvalidOperationException("Entra Audience must be configured.");
        }
        if (!Uri.TryCreate(Instance, UriKind.Absolute, out var instanceUri)
            || !string.Equals(instanceUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || instanceUri.AbsolutePath.Contains("common", StringComparison.OrdinalIgnoreCase)
            || instanceUri.AbsolutePath.Contains("organizations", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Entra Instance must be a strict single-tenant HTTPS authority.");
        }
        if (string.IsNullOrWhiteSpace(AuthenticationScheme))
        {
            throw new InvalidOperationException("AuthenticationScheme must be configured.");
        }
        if (MaxAclStaleness <= TimeSpan.Zero)
        {
            throw new InvalidOperationException("MaxAclStaleness must be positive.");
        }
    }

    public static SingleTenantEntraOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = new SingleTenantEntraOptions();
        configuration.GetSection(SectionName).Bind(options);
        return options;
    }
}

public static class EntraAuthenticationExtensions
{
    public static IServiceCollection AddSingleTenantEntraAuthentication(
        this IServiceCollection services,
        SingleTenantEntraOptions options,
        IConfigurationManager<OpenIdConnectConfiguration>? offlineOidcConfigurationManager = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        var directoryTenant = options.DirectoryTenantId.ToString("D");
        var normalizedInstance = options.Instance.TrimEnd('/') + "/";
        var v2Issuer = $"{normalizedInstance}{directoryTenant}/v2.0";
        var v1Issuer = $"https://sts.windows.net/{directoryTenant}/";

        services
            .AddAuthentication(options.AuthenticationScheme)
            .AddMicrosoftIdentityWebApi(
                jwt =>
                {
                    jwt.Authority = v2Issuer;
                    jwt.Audience = options.Audience;
                    jwt.MapInboundClaims = false;
                    jwt.SaveToken = false;
                    jwt.RequireHttpsMetadata = offlineOidcConfigurationManager is null;
                    if (offlineOidcConfigurationManager is not null)
                    {
                        jwt.ConfigurationManager = offlineOidcConfigurationManager;
                    }

                    jwt.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuers = [v2Issuer, v1Issuer],
                        ValidateAudience = true,
                        ValidAudiences = [options.Audience, options.ClientId],
                        ValidateLifetime = true,
                        RequireExpirationTime = true,
                        RequireSignedTokens = true,
                        ClockSkew = TimeSpan.FromMinutes(1),
                        RoleClaimType = "roles",
                        NameClaimType = "oid"
                    };

                    jwt.Events ??= new JwtBearerEvents();
                    var previousValidated = jwt.Events.OnTokenValidated;
                    jwt.Events.OnTokenValidated = async context =>
                    {
                        if (previousValidated is not null)
                        {
                            await previousValidated(context).ConfigureAwait(false);
                        }

                        if (context.SecurityToken is null)
                        {
                            context.Fail("Validated security token is missing.");
                            return;
                        }

                        context.Properties.IssuedUtc = new DateTimeOffset(
                            DateTime.SpecifyKind(context.SecurityToken.ValidFrom, DateTimeKind.Utc));
                        context.Properties.ExpiresUtc = new DateTimeOffset(
                            DateTime.SpecifyKind(context.SecurityToken.ValidTo, DateTimeKind.Utc));
                    };
                },
                identityOptions =>
                {
                    identityOptions.Instance = normalizedInstance;
                    identityOptions.TenantId = directoryTenant;
                    identityOptions.ClientId = options.ClientId;
                },
                jwtBearerScheme: options.AuthenticationScheme);

        return services;
    }
}
