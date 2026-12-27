using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;
using EmisorLocal;

var builder = WebApplication.CreateBuilder(args);

var cadena = builder.Configuration.GetConnectionString("Emisor")
    ?? "Data Source=/app/data/emisor.db";

builder.Services.AddDbContext<EmisorDbContext>(opciones => opciones
    .UseSqlite(cadena)
    .UseOpenIddict());

var emisor = builder.Configuration["Emisor:Issuer"] ?? "http://emisor:8080/";
var audiencia = builder.Configuration["Emisor:Audiencia"] ?? "eventos-api";
var clienteId = builder.Configuration["Emisor:ClienteId"] ?? "cliente-local";
var clienteSecreto = builder.Configuration["Emisor:ClienteSecreto"];
var rol = builder.Configuration["Emisor:Rol"] ?? "eventos.consumir";
if (string.IsNullOrWhiteSpace(clienteSecreto))
{
    throw new InvalidOperationException("Emisor:ClienteSecreto es obligatorio; se pasa por entorno.");
}

var (firma, cifrado) = Certificados.Cargar(builder.Configuration);

// La herramienta no anuncia el servidor y no habla HTTP fuera de Development.
builder.WebHost.ConfigureKestrel(opciones => opciones.AddServerHeader = false);

builder.Services.AddOpenIddict()
    .AddCore(opciones => opciones
        .UseEntityFrameworkCore()
        .UseDbContext<EmisorDbContext>())
    .AddServer(opciones =>
    {
        opciones.SetIssuer(new Uri(emisor));
        opciones.SetTokenEndpointUris("/connect/token");
        opciones.AllowClientCredentialsFlow();
        opciones.DisableAccessTokenEncryption();
        opciones.RegisterScopes("eventos");
        opciones.AddSigningCertificate(firma);
        opciones.AddEncryptionCertificate(cifrado);

        opciones.AddEventHandler<OpenIddictServerEvents.HandleTokenRequestContext>(constructor =>
            constructor.UseInlineHandler(contexto =>
            {
                if (contexto.Request?.GrantType != GrantTypes.ClientCredentials)
                {
                    return default;
                }

                var identidad = new ClaimsIdentity("Bearer", Claims.Name, "roles");
                identidad.AddClaim(new Claim(Claims.Subject, contexto.Request.ClientId!));
                identidad.AddClaim(new Claim("roles", rol));
                identidad.SetDestinations(_ => [Destinations.AccessToken]);

                var principal = new ClaimsPrincipal(identidad);
                principal.SetScopes("eventos");
                principal.SetResources(audiencia);
                contexto.Principal = principal;

                return default;
            }));

        var aspNetCore = opciones.UseAspNetCore();
        if (builder.Environment.IsDevelopment())
        {
            aspNetCore.DisableTransportSecurityRequirement();
        }
    });

var app = builder.Build();

await SembrarAsync(app, audiencia, clienteId, clienteSecreto);

app.MapGet("/health", () => Results.Ok(new { estado = "ok" }));
app.MapGet("/", () => Results.Ok(new
{
    emisor,
    audiencia,
    cliente = clienteId,
    roles = new[] { rol },
}));

app.Run();

static async Task SembrarAsync(
    WebApplication app,
    string audiencia,
    string clienteId,
    string clienteSecreto)
{
    await using var ambito = app.Services.CreateAsyncScope();
    var db = ambito.ServiceProvider.GetRequiredService<EmisorDbContext>();
    await db.Database.EnsureCreatedAsync();

    var scopes = ambito.ServiceProvider.GetRequiredService<IOpenIddictScopeManager>();
    if (await scopes.FindByNameAsync("eventos") is null)
    {
        await scopes.CreateAsync(new OpenIddictScopeDescriptor
        {
            Name = "eventos",
            DisplayName = "Eventos API",
            Resources = { audiencia },
        });
    }

    var aplicaciones = ambito.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
    var descriptor = new OpenIddictApplicationDescriptor
    {
        ClientId = clienteId,
        ClientSecret = clienteSecreto,
        ClientType = ClientTypes.Confidential,
        DisplayName = "Cliente local",
        Permissions =
        {
            Permissions.Endpoints.Token,
            Permissions.GrantTypes.ClientCredentials,
            Permissions.Prefixes.Scope + "eventos",
        },
    };

    var existente = await aplicaciones.FindByClientIdAsync(clienteId);
    if (existente is null)
    {
        await aplicaciones.CreateAsync(descriptor);
    }
    else
    {
        // Un cambio de secreto en el entorno se aplica al reiniciar; el
        // volumen de datos no se queda con el anterior.
        await aplicaciones.UpdateAsync(existente, descriptor);
    }
}

namespace EmisorLocal
{
    public sealed class EmisorDbContext(DbContextOptions<EmisorDbContext> options) : DbContext(options);

    internal static class Certificados
    {
        public static (X509Certificate2 Firma, X509Certificate2 Cifrado) Cargar(IConfiguration configuracion)
        {
            var ruta = configuracion["Emisor:Claves"] ?? "/app/keys";
            var contrasena = configuracion["Emisor:ClaveContrasena"];
            if (string.IsNullOrWhiteSpace(contrasena))
            {
                throw new InvalidOperationException("Emisor:ClaveContrasena es obligatoria; se pasa por entorno.");
            }

            Directory.CreateDirectory(ruta);

            return (
                CargarOCrear(Path.Combine(ruta, "firma.pfx"), "CN=emisor-local-firma", contrasena, X509KeyUsageFlags.DigitalSignature),
                CargarOCrear(Path.Combine(ruta, "cifrado.pfx"), "CN=emisor-local-cifrado", contrasena, X509KeyUsageFlags.KeyEncipherment));
        }

        private static X509Certificate2 CargarOCrear(
            string ruta,
            string nombre,
            string contrasena,
            X509KeyUsageFlags uso)
        {
            if (File.Exists(ruta))
            {
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(ruta, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                return X509CertificateLoader.LoadPkcs12FromFile(
                    ruta,
                    contrasena,
                    X509KeyStorageFlags.EphemeralKeySet);
            }

            using var rsa = RSA.Create(2048);
            var solicitud = new CertificateRequest(
                nombre,
                rsa,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);

            solicitud.CertificateExtensions.Add(
                new X509BasicConstraintsExtension(false, false, 0, false));
            solicitud.CertificateExtensions.Add(new X509KeyUsageExtension(uso, false));

            using var certificado = solicitud.CreateSelfSigned(
                DateTimeOffset.UtcNow.AddDays(-1),
                DateTimeOffset.UtcNow.AddYears(5));

            File.WriteAllBytes(ruta, certificado.Export(X509ContentType.Pfx, contrasena));

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(ruta, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            return X509CertificateLoader.LoadPkcs12FromFile(
                ruta,
                contrasena,
                X509KeyStorageFlags.EphemeralKeySet);
        }
    }
}

public partial class Program
{
}
