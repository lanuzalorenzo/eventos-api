using System.Reflection;
using System.Xml.Linq;
using EventosApi.Application.Eventos;
using EventosApi.Domain;
using EventosApi.Infrastructure.Persistencia;

namespace EventosApi.Tests.Arquitectura;

/// <summary>
/// Fija la regla de dependencias entre capas: el dominio no conoce a ningún
/// otro proyecto, la aplicación no conoce infraestructura ni el host, e
/// infraestructura no conoce el host. Así el diagrama de capas no se degrada.
/// </summary>
public sealed class DependenciasDeCapasTests
{
    private static readonly Dictionary<string, string[]> ReferenciasPermitidas = new()
    {
        ["EventosApi.Domain"] = [],
        ["EventosApi.Application"] = ["EventosApi.Domain"],
        ["EventosApi.Infrastructure"] = ["EventosApi.Application", "EventosApi.Domain"],
        ["EventosApi.Api"] =
        [
            "EventosApi.Application",
            "EventosApi.Infrastructure",
            "EventosApi.Domain",
        ],
        ["EmisorLocal"] = [],
    };

    private static List<string> EnsambladosReferenciados(Assembly ensamblado) =>
        ensamblado.GetReferencedAssemblies()
            .Select(referencia => referencia.Name ?? string.Empty)
            .ToList();

    private static bool EsEnsambladoDelProyecto(string nombre) =>
        nombre == "EventosApi" ||
        nombre.StartsWith("EventosApi.", StringComparison.Ordinal);

    private static bool EsDependenciaDeInfraestructura(string nombre) =>
        nombre.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) ||
        nombre.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
        nombre.StartsWith("Npgsql", StringComparison.Ordinal) ||
        nombre.StartsWith("Microsoft.Data.SqlClient", StringComparison.Ordinal) ||
        nombre.StartsWith("System.Data.SqlClient", StringComparison.Ordinal) ||
        nombre.StartsWith("System.Net.Http", StringComparison.Ordinal);

    [Fact]
    public void Dominio_no_referencia_otros_proyectos()
    {
        var prohibidos = EnsambladosReferenciados(typeof(Evento).Assembly)
            .Where(EsEnsambladoDelProyecto)
            .Where(nombre => nombre != "EventosApi.Domain")
            .ToList();

        Assert.Empty(prohibidos);
    }

    [Fact]
    public void Dominio_no_referencia_aspnet_core_ni_entity_framework()
    {
        var prohibidos = EnsambladosReferenciados(typeof(Evento).Assembly)
            .Where(EsDependenciaDeInfraestructura)
            .ToList();

        Assert.Empty(prohibidos);
    }

    [Fact]
    public void Aplicacion_no_referencia_ef_core_npgsql_http_ni_aspnet_core()
    {
        var prohibidos = EnsambladosReferenciados(typeof(ServicioEventos).Assembly)
            .Where(EsDependenciaDeInfraestructura)
            .ToList();

        Assert.Empty(prohibidos);
    }

    [Fact]
    public void Aplicacion_solo_referencia_el_dominio()
    {
        var prohibidos = EnsambladosReferenciados(typeof(ServicioEventos).Assembly)
            .Where(EsEnsambladoDelProyecto)
            .Where(nombre => nombre != "EventosApi.Domain")
            .ToList();

        Assert.Empty(prohibidos);
    }

    [Fact]
    public void Proyectos_declaran_solo_las_referencias_permitidas()
    {
        var raiz = DirectorioRaiz();
        var proyectos = Directory.EnumerateFiles(raiz, "*.csproj", SearchOption.AllDirectories)
            .Where(ruta => !ruta.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(ruta => !ruta.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(ruta => !Path.GetRelativePath(raiz, ruta).StartsWith($"tests{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();

        var infractores = new List<string>();
        foreach (var ruta in proyectos)
        {
            var proyecto = Path.GetFileNameWithoutExtension(ruta);
            if (!ReferenciasPermitidas.TryGetValue(proyecto, out var permitidas))
            {
                infractores.Add($"{proyecto}: proyecto sin regla de referencias");
                continue;
            }

            var declaradas = XDocument.Load(ruta)
                .Descendants()
                .Where(elemento => elemento.Name.LocalName == "ProjectReference")
                .Select(elemento => elemento.Attribute("Include")?.Value)
                .Where(valor => !string.IsNullOrWhiteSpace(valor))
                .Select(valor => Path.GetFileNameWithoutExtension(valor!.Replace('\\', Path.DirectorySeparatorChar)))
                .ToList();

            infractores.AddRange(declaradas
                .Where(referencia => !permitidas.Contains(referencia, StringComparer.Ordinal))
                .Select(referencia => $"{proyecto} -> {referencia}"));
        }

        Assert.Empty(infractores);
    }

    [Fact]
    public void Infraestructura_no_referencia_el_host()
    {
        var prohibidos = EnsambladosReferenciados(typeof(ColaEventos).Assembly)
            .Where(nombre => nombre is "EventosApi.Api" or "EventosApi")
            .ToList();

        Assert.Empty(prohibidos);
    }

    private static string DirectorioRaiz()
    {
        var directorio = new DirectoryInfo(AppContext.BaseDirectory);
        while (directorio is not null &&
               !File.Exists(Path.Combine(directorio.FullName, "EventosApi.slnx")))
        {
            directorio = directorio.Parent;
        }

        return directorio?.FullName
            ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }

    [Fact]
    public void Evento_no_expone_setters_publicos()
    {
        var infractores = typeof(Evento)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(propiedad => propiedad.SetMethod?.IsPublic == true)
            .Select(propiedad => $"{propiedad.DeclaringType?.Name}.{propiedad.Name}")
            .ToList();

        Assert.Empty(infractores);
    }
}
