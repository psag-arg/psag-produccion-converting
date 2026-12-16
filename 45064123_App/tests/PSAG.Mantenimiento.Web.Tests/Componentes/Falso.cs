using System.Reflection;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · bUnit: implementación de prueba de cualquier interfaz de servicio (DispatchProxy). Cada método responde lo
/// que se le configure por nombre; si no, el valor por defecto (Task completado con default, listas vacías). Así los
/// tests de páginas con muchos servicios inyectados no necesitan una clase por servicio.
/// </summary>
public class Falso<T> : DispatchProxy where T : class
{
    private readonly Dictionary<string, Func<object?[]?, object?>> _respuestas = [];

    public List<(string Metodo, object?[]? Argumentos)> Llamadas { get; } = [];

    public static (T Servicio, Falso<T> Control) Crear()
    {
        var proxy = Create<T, Falso<T>>();
        return (proxy, (Falso<T>)(object)proxy);
    }

    public Falso<T> Responder(string metodo, Func<object?[]?, object?> respuesta)
    {
        _respuestas[metodo] = respuesta;
        return this;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var metodo = targetMethod!;
        Llamadas.Add((metodo.Name, args));
        var tipo = metodo.ReturnType;
        object? valor = _respuestas.TryGetValue(metodo.Name, out var f) ? f(args) : null;
        if (tipo == typeof(void))
            return null;
        if (tipo == typeof(Task))
            return Task.CompletedTask;
        if (tipo.IsGenericType && tipo.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var interno = tipo.GetGenericArguments()[0];
            valor ??= PorDefecto(interno);
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(interno).Invoke(null, [valor]);
        }
        if (tipo.IsGenericType && tipo.GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            var interno = tipo.GetGenericArguments()[0];
            valor ??= PorDefecto(interno);
            return Activator.CreateInstance(tipo, valor);
        }
        if (tipo == typeof(ValueTask))
            return default(ValueTask);
        return valor ?? PorDefecto(tipo);
    }

    private static object? PorDefecto(Type tipo)
    {
        if (tipo.IsValueType)
            return Activator.CreateInstance(tipo);
        if (tipo.IsGenericType && tipo.GetGenericTypeDefinition() == typeof(List<>))
            return Activator.CreateInstance(tipo);
        return null;
    }
}
