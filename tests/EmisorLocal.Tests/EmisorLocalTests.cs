using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace EmisorLocal.Tests;

public sealed class EmisorLocalTests : IDisposable
{
    private readonly string raiz;
    private readonly WebApplicationFactory<Program> fabrica;
    private readonly Dictionary<string, string?> anteriores = [];

    public EmisorLocalTests()
    {
        raiz = Path.Combine(Path.GetTempPath(), "emisor-local-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(raiz);

        Configurar("Emisor__Issuer", "http://localhost/");
        Configurar("Emisor__Audiencia", "eventos-api");
        Configurar("Emisor__ClienteId", "cliente-local");
        Configurar("Emisor__ClienteSecreto", "prueba");
        Configurar("Emisor__ClaveContrasena", "prueba");
        Configurar("Emisor__Rol", "eventos.consumir");
        Configurar("Emisor__Claves", Path.Combine(raiz, "keys"));
        Configurar("ConnectionStrings__Emisor", $"Data Source={Path.Combine(raiz, "emisor.db")}");

        fabrica = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(constructor => constructor.UseEnvironment("Development"));
    }

    [Fact]
    public async Task Emite_un_token_con_audiencia_y_rol()
    {
        using var cliente = fabrica.CreateClient();
        using var respuesta = await cliente.PostAsync(
            "/connect/token",
            Formulario("cliente-local", "prueba", "eventos"));

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);

        using var documento = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync());
        var token = documento.RootElement.GetProperty("access_token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token));

        var partes = token!.Split('.');
        Assert.Equal(3, partes.Length);

        using var carga = JsonDocument.Parse(Base64Url(partes[1]));
        Assert.Equal("eventos-api", carga.RootElement.GetProperty("aud").GetString());
        Assert.Equal("eventos", carga.RootElement.GetProperty("scope").GetString());
        Assert.Equal("eventos.consumir", carga.RootElement.GetProperty("roles").GetString());
    }

    [Fact]
    public async Task El_token_valida_contra_el_jwks_publicado()
    {
        using var cliente = fabrica.CreateClient();
        using var respuesta = await cliente.PostAsync(
            "/connect/token",
            Formulario("cliente-local", "prueba", "eventos"));
        using var documento = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync());
        var token = documento.RootElement.GetProperty("access_token").GetString()!;

        var descubrimiento = await cliente.GetStringAsync("/.well-known/openid-configuration");
        using var configuracion = JsonDocument.Parse(descubrimiento);
        var jwksUri = configuracion.RootElement.GetProperty("jwks_uri").GetString()!;
        var jwks = await cliente.GetStringAsync(new Uri(jwksUri).PathAndQuery);

        var resultado = await new JsonWebTokenHandler().ValidateTokenAsync(
            token,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = "http://localhost/",
                ValidateAudience = true,
                ValidAudience = "eventos-api",
                ValidateLifetime = true,
                IssuerSigningKeys = new JsonWebKeySet(jwks).GetSigningKeys(),
            });

        Assert.True(resultado.IsValid);
    }

    [Fact]
    public void Un_pfx_existente_se_normaliza_a_600()
    {
        var ruta = Path.Combine(raiz, "keys");
        Directory.CreateDirectory(ruta);
        var pfx = Path.Combine(ruta, "firma.pfx");
        CrearPfx(pfx, "prueba");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                pfx,
                UnixFileMode.UserRead | UnixFileMode.UserWrite
                | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }

        using var cliente = fabrica.CreateClient();

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(pfx));
        }
    }

    [Fact]
    public async Task Un_cambio_de_secreto_se_aplica_al_reiniciar()
    {
        using (var cliente = fabrica.CreateClient())
        {
            using var respuesta = await cliente.PostAsync(
                "/connect/token",
                Formulario("cliente-local", "prueba", "eventos"));
            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        }

        fabrica.Dispose();
        Environment.SetEnvironmentVariable("Emisor__ClienteSecreto", "nuevo");

        using var segunda = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(constructor => constructor.UseEnvironment("Development"));
        using var clienteNuevo = segunda.CreateClient();

        using var conNuevo = await clienteNuevo.PostAsync(
            "/connect/token",
            Formulario("cliente-local", "nuevo", "eventos"));
        Assert.Equal(HttpStatusCode.OK, conNuevo.StatusCode);

        using var conViejo = await clienteNuevo.PostAsync(
            "/connect/token",
            Formulario("cliente-local", "prueba", "eventos"));
        Assert.Equal(HttpStatusCode.Unauthorized, conViejo.StatusCode);
    }

    [Fact]
    public async Task Rechaza_un_secreto_incorrecto()
    {
        using var cliente = fabrica.CreateClient();
        using var respuesta = await cliente.PostAsync(
            "/connect/token",
            Formulario("cliente-local", "otro", "eventos"));

        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
    }

    public void Dispose()
    {
        fabrica.Dispose();

        foreach (var (clave, valor) in anteriores)
        {
            Environment.SetEnvironmentVariable(clave, valor);
        }

        try
        {
            Directory.Delete(raiz, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private void Configurar(string clave, string valor)
    {
        anteriores[clave] = Environment.GetEnvironmentVariable(clave);
        Environment.SetEnvironmentVariable(clave, valor);
    }

    private static void CrearPfx(string ruta, string contrasena)
    {
        using var rsa = RSA.Create(2048);
        var solicitud = new CertificateRequest(
            "CN=emisor-local-firma",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        using var certificado = solicitud.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddYears(1));

        File.WriteAllBytes(ruta, certificado.Export(X509ContentType.Pfx, contrasena));
    }

    private static FormUrlEncodedContent Formulario(string cliente, string secreto, string alcance) =>
        new(
        [
            new KeyValuePair<string, string>("grant_type", "client_credentials"),
            new KeyValuePair<string, string>("client_id", cliente),
            new KeyValuePair<string, string>("client_secret", secreto),
            new KeyValuePair<string, string>("scope", alcance),
        ]);

    private static byte[] Base64Url(string valor)
    {
        var texto = valor.Replace('-', '+').Replace('_', '/');
        texto += new string('=', (4 - texto.Length % 4) % 4);
        return Convert.FromBase64String(texto);
    }
}
