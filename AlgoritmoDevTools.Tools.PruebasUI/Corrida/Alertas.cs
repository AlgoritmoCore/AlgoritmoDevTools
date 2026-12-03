using System.Text.RegularExpressions;

namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>Un defecto detectado en una falla. <paramref name="Registrado"/> es su número, o null si es nuevo.</summary>
public sealed record Alerta(string Tipo, string Detalle, string? Registrado, string? Estado, string? Archivo)
{
    public override string ToString() => Registrado ?? $"NUEVO {Detalle}";

    /// <summary>Un defecto registrado que todavía no se corrigió: la falla que lo delata cuenta como DEFECTO, no como FALLO.</summary>
    public bool Abierta => Registrado is not null && Alertas.EstaAbierto(Estado);
}

/// <summary>Una entrada de <c>Defectos\</c>; <paramref name="Archivo"/> es relativo a la raíz del repo de pruebas.</summary>
public sealed record Defecto(string Numero, string Titulo, string Estado, IReadOnlyList<string> SeDetectaPor, string Archivo)
{
    /// <summary>Todavía no se corrigió: vale su rodeo (<c>siDefecto</c>) y la falla que lo delata cuenta como DEFECTO.</summary>
    public bool Abierto => Alertas.EstaAbierto(Estado);

    /// <summary>
    /// Si la falla es la de este defecto: contiene uno de sus textos. Un defecto sin texto propio (de comportamiento) no
    /// tiene cómo reconocerse, así que cualquier falla cuenta.
    /// </summary>
    public bool Delata(string falla) => SeDetectaPor.Count == 0 || SeDetectaPor.Any(t => falla.Contains(t, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Defectos que una prueba reproduce sin ser del item (framework, componente compartido, recurso faltante, otro
/// desarrollo). El registro es la carpeta <c>Defectos\</c>: un .md por defecto que empieza con "# DI-nnn · título", con
/// "**Estado:**" y, si tiene un texto propio, "**Se detecta por:**" con los textos entre comillas invertidas. Portado de
/// <c>_pruebas-ui</c> (Infra\Alertas.cs).
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static partial class Alertas
{
    /// <summary>Lo que delata un defecto en la falla: los textos del registro (en el motivo o la consola) y las claves de recurso citadas entre « ».</summary>
    public static List<Alerta> Detectar(ConfiguracionDePruebas configuracion, string? motivo, IEnumerable<string> consola)
    {
        var textos = consola.Prepend(motivo ?? "").ToList();
        var alertas = new List<Alerta>();
        foreach (var defecto in Registro(configuracion))
        {
            var texto = defecto.SeDetectaPor.FirstOrDefault(t => textos.Any(l => l.Contains(t, StringComparison.OrdinalIgnoreCase)));
            if (texto is not null)
            {
                alertas.Add(new(defecto.Titulo, texto, defecto.Numero, defecto.Estado, defecto.Archivo));
            }
        }
        foreach (Match clave in ClaveCitada().Matches(motivo ?? ""))
        {
            if (!alertas.Any(a => a.Detalle.Equals(clave.Groups[1].Value, StringComparison.OrdinalIgnoreCase)))
            {
                alertas.Add(new("Recurso faltante: la pantalla muestra la clave en lugar del texto", clave.Groups[1].Value, null, null, null));
            }
        }
        return alertas;
    }

    /// <summary>Un texto que es sólo "Clase.Clave": el recurso no está cargado y el usuario ve la clave.</summary>
    public static bool EsClaveDeRecurso(string texto) => ClaveDeRecurso().IsMatch(texto.Trim());

    /// <summary>Todas las entradas de <c>Defectos\</c>, salvo su README.</summary>
    public static List<Defecto> Registro(ConfiguracionDePruebas configuracion)
    {
        if (!Directory.Exists(configuracion.Defectos))
        {
            return [];
        }
        return Directory.EnumerateFiles(configuracion.Defectos, "*.md", SearchOption.AllDirectories)
            .Where(a => !Path.GetFileName(a).Equals("README.md", StringComparison.OrdinalIgnoreCase))
            .Select(a => Leer(a, Path.GetRelativePath(configuracion.Raiz, a)))
            .OfType<Defecto>()
            .ToList();
    }

    /// <summary>Si un estado (la línea <c>**Estado:**</c>) es de un defecto que sigue: todo menos "corregido".</summary>
    public static bool EstaAbierto(string? estado) => !(estado ?? "").TrimStart().StartsWith("corregido", StringComparison.OrdinalIgnoreCase);

    /// <summary>El próximo número libre: DI-nnn.</summary>
    public static string ProximoNumero(IEnumerable<Defecto> registro) =>
        $"DI-{registro.Select(d => int.TryParse(d.Numero.AsSpan(3), out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1:000}";

    private static Defecto? Leer(string archivo, string relativo)
    {
        string? numero = null, titulo = null, estado = null;
        var textos = new List<string>();
        foreach (var linea in File.ReadLines(archivo))
        {
            if (numero is null && Encabezado().Match(linea) is { Success: true } encabezado)
            {
                (numero, titulo) = (encabezado.Groups[1].Value, encabezado.Groups[2].Value.Trim());
            }
            else if (linea.Contains("**Estado:**"))
            {
                estado = linea[(linea.IndexOf("**Estado:**") + "**Estado:**".Length)..].Trim();
            }
            else if (linea.Contains("**Se detecta por:**"))
            {
                textos.AddRange(EntreComillas().Matches(linea).Select(m => m.Groups[1].Value));
            }
        }
        return numero is null ? null : new(numero, titulo!, estado ?? "sin estado", textos, relativo);
    }

    [GeneratedRegex(@"^[A-Z][A-Za-z0-9]+(\.[A-Z][A-Za-z0-9]+)+$")]
    private static partial Regex ClaveDeRecurso();

    [GeneratedRegex(@"«([A-Z][A-Za-z0-9]+(?:\.[A-Z][A-Za-z0-9]+)+)»")]
    private static partial Regex ClaveCitada();

    [GeneratedRegex(@"^#{1,2}\s+(DI-\d+)\s*[·:—-]\s*(.+)$")]
    private static partial Regex Encabezado();

    [GeneratedRegex(@"`([^`]+)`")]
    private static partial Regex EntreComillas();
}
