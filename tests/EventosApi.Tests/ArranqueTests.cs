using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EventosApi.Tests;

/// <summary>El host no arranca sin emisor ni audiencia: no hay modo anónimo.</summary>
public sealed class ArranqueTests
{
    [Fact]
    public void Sin_emisor_ni_audiencia_el_arranque_falla()
    {
        using var fabrica = new FabricaSinAutenticacion();

        var error = Assert.Throws<InvalidOperationException>(() => fabrica.CreateClient());

        Assert.Contains("modo anónimo", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Permitir_http_local_fuera_de_development_falla()
    {
        using var fabrica = new FabricaConHttpLocal("Production");

        var error = Assert.Throws<InvalidOperationException>(() => fabrica.CreateClient());

        Assert.Contains("solo se admite en Development", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Permitir_http_local_en_development_arranca()
    {
        using var fabrica = new FabricaConHttpLocal("Development");

        using var cliente = fabrica.CreateClient();

        var opciones = fabrica.Services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.NotNull(cliente);
        Assert.False(opciones.RequireHttpsMetadata);
    }

    private sealed class FabricaConHttpLocal(string entorno) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(entorno);
            builder.UseSetting("Autenticacion:Emisor", "http://localhost:5080/");
            builder.UseSetting("Autenticacion:Audiencia", "eventos-api");
            builder.UseSetting("Autenticacion:PermitirHttpLocal", "true");
            builder.UseSetting(
                "ConnectionStrings:Cola",
                "Host=127.0.0.1;Port=1;Database=eventos;Username=eventos;Password=eventos-local");
            builder.UseSetting("Database:MigrarAlArrancar", "false");
        }
    }

    private sealed class FabricaSinAutenticacion : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Autenticacion:Emisor", string.Empty);
            builder.UseSetting("Autenticacion:Audiencia", string.Empty);
            builder.UseSetting(
                "ConnectionStrings:Cola",
                "Host=127.0.0.1;Port=1;Database=eventos;Username=eventos;Password=eventos-local");
            builder.UseSetting("Database:MigrarAlArrancar", "false");
        }
    }
}
