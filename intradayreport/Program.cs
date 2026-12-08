using System.Reflection;
using System.Text.Json;
using intradayreport;
using Axpo;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<Worker>();
// var service = new PowerService();
// service.

var host = builder.Build();

var options = new JsonSerializerOptions { WriteIndented = true };

// 1. Cargamos el ensamblado directamente desde el tipo PowerService
var assembly = typeof(PowerService).Assembly;

// 2. Recorremos todas las clases públicas de la DLL
foreach (var type in assembly.GetExportedTypes().Where(t => t.IsClass && !t.IsAbstract))
{
    Console.WriteLine($"=== CLASE: {type.FullName} ===");

    // Intentamos instanciar la clase si tiene constructor sin parámetros
    object? instance = null;
    if (type.GetConstructor(Type.EmptyTypes) != null)
    {
        instance = Activator.CreateInstance(type);
    }

    // 3. Obtenemos solo los métodos propios de la clase (ignorando ToString, Equals, etc.)
    var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                      .Where(m => !m.IsSpecialName); // Ignora getters/setters de propiedades

    foreach (var method in methods)
    {
        Console.WriteLine($"\n-> Método: {method.Name}({string.Join(", ", method.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"))})");
        Console.WriteLine($"   Devuelve: {method.ReturnType.Name}");

        try
        {
            // Preparamos parámetros por defecto según el tipo que pida el método
            var parameters = method.GetParameters();
            var param = new object?[parameters.Length];

            for (int i = 0; i < parameters.Length; i++)
            {
                var paramType = parameters[i].ParameterType;
                if (paramType == typeof(DateTime))
                    param[i] = DateTime.Today; // Si pide una fecha, le pasamos hoy
                else if (paramType.IsValueType)
                    param[i] = Activator.CreateInstance(paramType); // 0, false, etc.
                else
                    param[i] = null;
            }

            // 4. Ejecutamos el método
            object? result = method.Invoke(method.IsStatic ? null : instance, param);

            // 5. Si el método es asíncrono (devuelve Task o Task<T>), esperamos su resultado
            if (result is Task task)
            {
                await task;
                var resultProperty = task.GetType().GetProperty("Result");
                result = resultProperty?.GetValue(task);
            }

            if (result is System.Collections.IEnumerable enumerable && result is not string)
            {
                var enumerator = enumerable.GetEnumerator();
                if (enumerator.MoveNext())
                {
                    result = enumerator.Current;
                    Console.WriteLine("   (Mostrando solo el primer elemento de la colección)");
                }
                else
                {
                    result = "[] (Colección vacía)";
                }
            }
            // 6. Imprimimos el resultado convertido a JSON legible
            if (result == null)
            {
                Console.WriteLine("   Resultado: [null / void]");
            }
            else
            {
                string json = JsonSerializer.Serialize(result, options);
                Console.WriteLine($"   Resultado:\n{json}");
            }
        }
        catch (TargetInvocationException ex)
        {
            // Esta librería suele lanzar excepciones simuladas de red/servicio aleatoriamente
            Console.WriteLine($"   [Excepción controlada al ejecutar]: {ex.InnerException?.GetType().Name} - {ex.InnerException?.Message}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"   [Error]: {ex.Message}");
        }
    }
}

host.Run();
