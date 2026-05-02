using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public sealed class ReflectionToolService : IReflectionToolService
{
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public Task<ToolCallResultDto> ExecuteAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return request.ToolName switch
        {
            "InspectDotNetAssembly" => Task.FromResult(InspectAssembly(request)),
            "InvokeDotNetMethod" => InvokeMethodAsync(request, cancellationToken),
            "InspectEntityFrameworkModel" => Task.FromResult(InspectEntityFrameworkModel(request)),
            _ => Task.FromResult(Fail(request.ToolName, "Unknown reflection tool."))
        };
    }

    private ToolCallResultDto InspectAssembly(ToolCallRequestDto request)
    {
        try
        {
            var assemblyPath = GetRequired(request, "assemblyPath");
            var includeNonPublic = ParseBool(GetOptional(request, "includeNonPublic"), false);
            var maxTypes = ParseInt(GetOptional(request, "maxTypes"), 50);
            var maxMembers = ParseInt(GetOptional(request, "maxMembers"), 20);
            var typeNameFilter = GetOptional(request, "typeNameFilter");
            var namespaceFilter = GetOptional(request, "namespaceFilter");
            var includeMethods = ParseBool(GetOptional(request, "includeMethods"), true);
            var includeProperties = ParseBool(GetOptional(request, "includeProperties"), true);
            var includeFields = ParseBool(GetOptional(request, "includeFields"), false);
            var includeEvents = ParseBool(GetOptional(request, "includeEvents"), true);

            using var scope = LoadScope.Open(assemblyPath);
            var assembly = scope.RootAssembly;
            var bindingFlags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
            if (includeNonPublic)
            {
                bindingFlags |= BindingFlags.NonPublic;
            }

            var allTypes = SafeGetTypes(assembly)
                .Where(t => Matches(typeNameFilter, t.Name) || Matches(typeNameFilter, t.FullName))
                .Where(t => string.IsNullOrWhiteSpace(namespaceFilter) || Matches(namespaceFilter, t.Namespace))
                .OrderBy(t => t.FullName)
                .ToList();

            var payload = new
            {
                AssemblyPath = Path.GetFullPath(assemblyPath),
                AssemblyFullName = assembly.FullName,
                EntryPoint = assembly.EntryPoint is null ? null : BuildMethodSignature(assembly.EntryPoint),
                TargetFramework = assembly.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()?.FrameworkName,
                ReferencedAssemblies = assembly.GetReferencedAssemblies().Select(a => a.FullName).OrderBy(x => x).ToList(),
                DiscoveredDbContextTypes = allTypes.Where(IsDbContextType).Select(t => t.FullName).Where(x => x is not null).ToList(),
                Types = allTypes.Take(Math.Max(1, maxTypes)).Select(t => new
                {
                    FullName = t.FullName,
                    Namespace = t.Namespace,
                    TypeKind = GetTypeKind(t),
                    BaseType = t.BaseType?.FullName,
                    Interfaces = t.GetInterfaces().Select(i => i.FullName).Where(x => x is not null).OrderBy(x => x).ToList(),
                    Constructors = t.GetConstructors(bindingFlags).Take(Math.Max(1, maxMembers)).Select(BuildConstructorSignature).ToList(),
                    Methods = includeMethods
                        ? t.GetMethods(bindingFlags | BindingFlags.DeclaredOnly)
                            .Where(m => !m.IsSpecialName)
                            .OrderBy(m => m.Name)
                            .Take(Math.Max(1, maxMembers))
                            .Select(BuildMethodSignature)
                            .ToList()
                        : new List<string>(),
                    Properties = includeProperties
                        ? t.GetProperties(bindingFlags | BindingFlags.DeclaredOnly)
                            .OrderBy(p => p.Name)
                            .Take(Math.Max(1, maxMembers))
                            .Select(p => $"{FriendlyTypeName(p.PropertyType)} {p.Name} {{ {(p.CanRead ? "get; " : string.Empty)}{(p.CanWrite ? "set;" : string.Empty)} }}".Trim())
                            .ToList()
                        : new List<string>(),
                    Fields = includeFields
                        ? t.GetFields(bindingFlags | BindingFlags.DeclaredOnly)
                            .OrderBy(f => f.Name)
                            .Take(Math.Max(1, maxMembers))
                            .Select(f => $"{FriendlyTypeName(f.FieldType)} {f.Name}")
                            .ToList()
                        : new List<string>(),
                    Events = includeEvents
                        ? t.GetEvents(bindingFlags | BindingFlags.DeclaredOnly)
                            .OrderBy(e => e.Name)
                            .Take(Math.Max(1, maxMembers))
                            .Select(e => $"{FriendlyTypeName(e.EventHandlerType)} {e.Name}")
                            .ToList()
                        : new List<string>()
                }).ToList()
            };

            return Ok(request.ToolName, JsonSerializer.Serialize(payload, _jsonOptions));
        }
        catch (Exception ex)
        {
            return Fail(request.ToolName, ex.ToString());
        }
    }

    private async Task<ToolCallResultDto> InvokeMethodAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        try
        {
            var assemblyPath = GetRequired(request, "assemblyPath");
            var typeName = GetRequired(request, "typeName");
            var methodName = GetRequired(request, "methodName");
            var constructorArgsJson = GetOptional(request, "constructorArgumentsJson");
            var methodArgsJson = GetOptional(request, "methodArgumentsJson");
            var parameterTypeNamesJson = GetOptional(request, "parameterTypeNamesJson");

            using var scope = LoadScope.Open(assemblyPath);
            var assembly = scope.RootAssembly;
            var targetType = assembly.GetType(typeName, throwOnError: true, ignoreCase: false)
                ?? throw new InvalidOperationException($"Type not found: {typeName}");

            var constructorArgs = ParseJsonArray(constructorArgsJson);
            var methodArgs = ParseJsonArray(methodArgsJson);
            var parameterTypeNames = ParseStringArray(parameterTypeNamesJson);
            var method = ResolveMethod(targetType, methodName, methodArgs.Count, parameterTypeNames);
            var parameters = method.GetParameters();
            var convertedArgs = ConvertArguments(methodArgs, parameters, scope);

            object? instance = null;
            if (!method.IsStatic)
            {
                instance = CreateInstance(targetType, constructorArgs, scope);
            }

            var rawResult = method.Invoke(instance, convertedArgs);
            var awaitedResult = await AwaitIfNeededAsync(rawResult, cancellationToken);
            var payload = new
            {
                AssemblyPath = Path.GetFullPath(assemblyPath),
                TypeName = targetType.FullName,
                Method = BuildMethodSignature(method),
                IsStatic = method.IsStatic,
                ConstructorArguments = constructorArgs,
                MethodArguments = methodArgs,
                ResultType = awaitedResult?.GetType().FullName,
                Result = ToSerializable(awaitedResult)
            };
            return Ok(request.ToolName, JsonSerializer.Serialize(payload, _jsonOptions));
        }
        catch (TargetInvocationException ex)
        {
            return Fail(request.ToolName, ex.InnerException?.ToString() ?? ex.ToString());
        }
        catch (Exception ex)
        {
            return Fail(request.ToolName, ex.ToString());
        }
    }

    private ToolCallResultDto InspectEntityFrameworkModel(ToolCallRequestDto request)
    {
        try
        {
            var assemblyPath = GetRequired(request, "assemblyPath");
            var requestedDbContextType = GetOptional(request, "dbContextType");
            var constructorArgsJson = GetOptional(request, "constructorArgumentsJson");
            var maxEntities = ParseInt(GetOptional(request, "maxEntities"), 100);

            using var scope = LoadScope.Open(assemblyPath);
            var assembly = scope.RootAssembly;
            var dbContextTypes = SafeGetTypes(assembly).Where(IsDbContextType).OrderBy(t => t.FullName).ToList();
            if (dbContextTypes.Count == 0)
            {
                return Ok(request.ToolName, JsonSerializer.Serialize(new
                {
                    AssemblyPath = Path.GetFullPath(assemblyPath),
                    DbContextTypes = Array.Empty<string>(),
                    ModelInspection = (object?)null,
                    Notes = "No DbContext-derived types were found in the assembly."
                }, _jsonOptions));
            }

            var targetType = !string.IsNullOrWhiteSpace(requestedDbContextType)
                ? assembly.GetType(requestedDbContextType!, throwOnError: false, ignoreCase: false)
                : dbContextTypes.First();
            if (targetType is null)
            {
                throw new InvalidOperationException($"DbContext type not found: {requestedDbContextType}");
            }

            var constructorArgs = ParseJsonArray(constructorArgsJson);
            object? contextInstance = null;
            object? model = null;
            string? modelError = null;

            try
            {
                contextInstance = CreateInstance(targetType, constructorArgs, scope);
                model = targetType.GetProperty("Model", BindingFlags.Instance | BindingFlags.Public)?.GetValue(contextInstance);
            }
            catch (Exception ex)
            {
                modelError = ex.Message;
            }

            var entities = new List<object>();
            if (model is not null)
            {
                var getEntityTypes = model.GetType().GetMethod("GetEntityTypes", BindingFlags.Instance | BindingFlags.Public);
                var entityTypes = getEntityTypes?.Invoke(model, null) as IEnumerable;
                if (entityTypes is not null)
                {
                    foreach (var entityType in entityTypes.Cast<object>().Take(Math.Max(1, maxEntities)))
                    {
                        var clrType = entityType.GetType().GetProperty("ClrType", BindingFlags.Instance | BindingFlags.Public)?.GetValue(entityType) as Type;
                        var propertiesMethod = entityType.GetType().GetMethod("GetProperties", BindingFlags.Instance | BindingFlags.Public);
                        var rawProperties = propertiesMethod?.Invoke(entityType, null) as IEnumerable;
                        var properties = rawProperties is null
                            ? new List<object>()
                            : rawProperties.Cast<object>()
                                .Select(p => (object)new
                                {
                                    Name = p.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public)?.GetValue(p)?.ToString(),
                                    ClrType = (p.GetType().GetProperty("ClrType", BindingFlags.Instance | BindingFlags.Public)?.GetValue(p) as Type)?.FullName
                                })
                                .ToList();

                        entities.Add(new
                        {
                            EntityType = clrType?.FullName,
                            Properties = properties
                        });
                    }
                }
            }

            var payload = new
            {
                AssemblyPath = Path.GetFullPath(assemblyPath),
                DbContextTypes = dbContextTypes.Select(t => t.FullName).Where(x => x is not null).ToList(),
                SelectedDbContextType = targetType.FullName,
                ConstructorArguments = constructorArgs,
                ModelInspection = model is null ? null : new { EntityCount = entities.Count, Entities = entities },
                Notes = model is null
                    ? $"DbContext type was discovered, but model inspection could not run. {modelError}".Trim()
                    : "Entity Framework model inspected successfully."
            };
            return Ok(request.ToolName, JsonSerializer.Serialize(payload, _jsonOptions));
        }
        catch (TargetInvocationException ex)
        {
            return Fail(request.ToolName, ex.InnerException?.ToString() ?? ex.ToString());
        }
        catch (Exception ex)
        {
            return Fail(request.ToolName, ex.ToString());
        }
    }

    private static object?[] ConvertArguments(IReadOnlyList<JsonElement> values, ParameterInfo[] parameters, LoadScope scope)
    {
        if (values.Count != parameters.Length)
        {
            throw new InvalidOperationException($"Argument count mismatch. Provided {values.Count}, expected {parameters.Length}.");
        }

        var result = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            result[i] = ConvertJsonElement(values[i], parameters[i].ParameterType, scope);
        }
        return result;
    }

    private static object? CreateInstance(Type type, IReadOnlyList<JsonElement> constructorArgs, LoadScope scope)
    {
        if (constructorArgs.Count == 0)
        {
            var defaultCtor = type.GetConstructor(Type.EmptyTypes);
            if (defaultCtor is null)
            {
                throw new InvalidOperationException($"Type {type.FullName} does not have a parameterless constructor. Provide constructorArgumentsJson.");
            }
            return Activator.CreateInstance(type);
        }

        var ctor = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(c => c.GetParameters().Length == constructorArgs.Count)
            ?? throw new InvalidOperationException($"No constructor with {constructorArgs.Count} argument(s) found for {type.FullName}.");
        var converted = ConvertArguments(constructorArgs, ctor.GetParameters(), scope);
        return ctor.Invoke(converted);
    }

    private static MethodInfo ResolveMethod(Type type, string methodName, int argumentCount, IReadOnlyList<string> parameterTypeNames)
    {
        var candidates = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
            .Where(m => string.Equals(m.Name, methodName, StringComparison.Ordinal))
            .Where(m => m.GetParameters().Length == argumentCount)
            .ToList();

        if (parameterTypeNames.Count > 0)
        {
            candidates = candidates.Where(m =>
            {
                var ps = m.GetParameters();
                if (ps.Length != parameterTypeNames.Count) return false;
                for (var i = 0; i < ps.Length; i++)
                {
                    if (!string.Equals(ps[i].ParameterType.FullName, parameterTypeNames[i], StringComparison.Ordinal) &&
                        !string.Equals(ps[i].ParameterType.Name, parameterTypeNames[i], StringComparison.Ordinal))
                    {
                        return false;
                    }
                }
                return true;
            }).ToList();
        }

        if (candidates.Count == 0)
        {
            throw new InvalidOperationException($"Method not found: {type.FullName}.{methodName} with {argumentCount} parameter(s).");
        }

        if (candidates.Count > 1)
        {
            throw new InvalidOperationException($"Ambiguous method match for {type.FullName}.{methodName}. Provide parameterTypeNamesJson to disambiguate.");
        }

        return candidates[0];
    }

    private static async Task<object?> AwaitIfNeededAsync(object? rawResult, CancellationToken cancellationToken)
    {
        if (rawResult is not Task task)
        {
            return rawResult;
        }

        await task.WaitAsync(cancellationToken);
        var resultProperty = task.GetType().GetProperty("Result", BindingFlags.Instance | BindingFlags.Public);
        return resultProperty?.GetValue(task);
    }

    private static object? ConvertJsonElement(JsonElement element, Type targetType, LoadScope scope)
    {
        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (element.ValueKind == JsonValueKind.Null)
        {
            return targetType.IsValueType && Nullable.GetUnderlyingType(targetType) is null
                ? Activator.CreateInstance(targetType)
                : null;
        }

        if (underlying == typeof(string)) return element.ToString();
        if (underlying == typeof(bool)) return element.GetBoolean();
        if (underlying == typeof(int)) return element.GetInt32();
        if (underlying == typeof(long)) return element.GetInt64();
        if (underlying == typeof(double)) return element.GetDouble();
        if (underlying == typeof(float)) return element.GetSingle();
        if (underlying == typeof(decimal)) return element.GetDecimal();
        if (underlying == typeof(Guid)) return element.GetGuid();
        if (underlying == typeof(DateTime)) return element.GetDateTime();
        if (underlying.IsEnum)
        {
            return element.ValueKind == JsonValueKind.Number
                ? Enum.ToObject(underlying, element.GetInt32())
                : Enum.Parse(underlying, element.ToString()!, ignoreCase: true);
        }

        if (underlying.IsArray && element.ValueKind == JsonValueKind.Array)
        {
            var elementType = underlying.GetElementType()!;
            var source = element.EnumerateArray().ToList();
            var array = Array.CreateInstance(elementType, source.Count);
            for (var i = 0; i < source.Count; i++)
            {
                array.SetValue(ConvertJsonElement(source[i], elementType, scope), i);
            }
            return array;
        }

        if (underlying.IsClass || underlying.IsValueType)
        {
            var json = element.GetRawText();
            return JsonSerializer.Deserialize(json, underlying, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
        }

        throw new InvalidOperationException($"Unsupported argument type: {targetType.FullName}");
    }

    private static object? ToSerializable(object? value)
    {
        if (value is null) return null;
        var type = value.GetType();
        if (type.IsPrimitive || value is string || value is decimal || value is Guid || value is DateTime) return value;
        if (value is IEnumerable enumerable)
        {
            var list = new List<object?>();
            foreach (var item in enumerable)
            {
                list.Add(ToSerializable(item));
            }
            return list;
        }

        try
        {
            var json = JsonSerializer.Serialize(value);
            return JsonSerializer.Deserialize<JsonElement>(json);
        }
        catch
        {
            return value.ToString();
        }
    }

    private static IReadOnlyList<JsonElement> ParseJsonArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<JsonElement>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Expected a JSON array.");
        }
        return doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToList();
    }

    private static IReadOnlyList<string> ParseStringArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<string>();
        return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
    }

    private static IEnumerable<Type> SafeGetTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t is not null)!;
        }
    }

    private static bool IsDbContextType(Type type)
    {
        for (var current = type; current is not null; current = current.BaseType!)
        {
            if (string.Equals(current.FullName, "Microsoft.EntityFrameworkCore.DbContext", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool Matches(string? filter, string? value)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        return !string.IsNullOrWhiteSpace(value) && value.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetTypeKind(Type type)
        => type.IsClass ? "Class"
         : type.IsInterface ? "Interface"
         : type.IsEnum ? "Enum"
         : type.IsValueType ? "Struct"
         : "Type";

    private static string BuildMethodSignature(MethodInfo method)
    {
        var visibility = method.IsPublic ? "public" : method.IsPrivate ? "private" : method.IsFamily ? "protected" : "internal";
        var staticMarker = method.IsStatic ? " static" : string.Empty;
        var parameters = string.Join(", ", method.GetParameters().Select(p => $"{FriendlyTypeName(p.ParameterType)} {p.Name}"));
        return $"{visibility}{staticMarker} {FriendlyTypeName(method.ReturnType)} {method.Name}({parameters})";
    }

    private static string BuildConstructorSignature(ConstructorInfo ctor)
    {
        var visibility = ctor.IsPublic ? "public" : ctor.IsPrivate ? "private" : ctor.IsFamily ? "protected" : "internal";
        var parameters = string.Join(", ", ctor.GetParameters().Select(p => $"{FriendlyTypeName(p.ParameterType)} {p.Name}"));
        return $"{visibility} {ctor.DeclaringType?.Name}({parameters})";
    }

    private static string FriendlyTypeName(Type? type)
    {
        if (type is null) return "void";
        if (!type.IsGenericType) return type.Name;
        var baseName = type.Name[..type.Name.IndexOf('`')];
        var genericArgs = string.Join(", ", type.GetGenericArguments().Select(FriendlyTypeName));
        return $"{baseName}<{genericArgs}>";
    }

    private static string GetRequired(ToolCallRequestDto request, string name)
        => request.Arguments.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Missing required argument: {name}");

    private static string? GetOptional(ToolCallRequestDto request, string name)
        => request.Arguments.TryGetValue(name, out var value) ? value : null;

    private static bool ParseBool(string? value, bool defaultValue)
        => bool.TryParse(value, out var parsed) ? parsed : defaultValue;

    private static int ParseInt(string? value, int defaultValue)
        => int.TryParse(value, out var parsed) ? parsed : defaultValue;

    private static ToolCallResultDto Ok(string toolName, string result)
        => new() { Success = true, ToolName = toolName, Result = result };

    private static ToolCallResultDto Fail(string toolName, string error)
        => new() { Success = false, ToolName = toolName, Result = error };

    private sealed class ReflectionLoadContext : AssemblyLoadContext
    {
        public ReflectionLoadContext(string name)
            : base(name, isCollectible: true)
        {
        }

        public IntPtr LoadNativeLibrary(string path) => LoadUnmanagedDllFromPath(path);
    }

    private sealed class LoadScope : IDisposable
    {
        private readonly ReflectionLoadContext _context;
        public Assembly RootAssembly { get; }

        private LoadScope(string assemblyPath)
        {
            var fullPath = Path.GetFullPath(assemblyPath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("Assembly file not found.", fullPath);
            }

            _context = new ReflectionLoadContext($"ReflectionTool_{Guid.NewGuid():N}");
            var resolver = new AssemblyDependencyResolver(fullPath);
            _context.Resolving += (_, assemblyName) =>
            {
                var resolvedPath = resolver.ResolveAssemblyToPath(assemblyName);
                return resolvedPath is null ? null : _context.LoadFromAssemblyPath(resolvedPath);
            };
            _context.ResolvingUnmanagedDll += (_, unmanagedDllName) =>
            {
                var resolvedPath = resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
                return resolvedPath is null ? IntPtr.Zero : _context.LoadNativeLibrary(resolvedPath);
            };
            RootAssembly = _context.LoadFromAssemblyPath(fullPath);
        }

        public static LoadScope Open(string assemblyPath) => new(assemblyPath);

        public void Dispose()
        {
            _context.Unload();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }
}
