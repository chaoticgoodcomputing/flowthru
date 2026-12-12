using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Flowthru.Data.Storage;

/// <summary>
/// Factory for creating schema instances during deserialization. Handles
/// both traditional parameterless-constructor records and modern records
/// with <c>required</c> members or positional constructors.
/// </summary>
/// <remarks>
/// <para>
/// Properties on the returned instance are populated by the format
/// converter via reflection after construction; this activator's role is
/// only to allocate. Validation happens at the Flow boundaries — pre-flight
/// for raw inputs, type-checking for step outputs — not here.
/// </para>
/// <para>
/// Three strategies, cached per type. Each of the first two runs a
/// constructor, so <c>{ get; init; } = …</c> property initializers run and a
/// key missing from stored data reads as the declared default:
/// </para>
/// <list type="bullet">
/// <item><strong>Fast path</strong>: parameterless constructor (including a
///   record with <c>required</c> members) via compiled expression tree.</item>
/// <item><strong>Default arguments</strong>: for a type with no parameterless
///   constructor (a positional record), its public constructor with the fewest
///   parameters, each passed its type's default; the converter then sets the
///   properties it reads.</item>
/// <item><strong>Fallback</strong>: <see cref="RuntimeHelpers.GetUninitializedObject"/>
///   when no constructor is usable or the constructor throws on default
///   arguments. Initializers don't run here.</item>
/// </list>
/// </remarks>
public static class SchemaActivator
{
  private static readonly ConcurrentDictionary<Type, InstantiationStrategy> _strategyCache = new();
  private static readonly ConcurrentDictionary<Type, Delegate> _factoryCache = new();

  /// <summary>Creates an instance of <typeparamref name="T"/> using the optimal strategy.</summary>
  public static T CreateInstance<T>()
    where T : notnull
  {
    var type = typeof(T);
    if (type.IsAbstract || type.IsInterface)
    {
      throw new InvalidOperationException(
        $"Cannot instantiate abstract type or interface: {type.FullName}"
      );
    }

    var strategy = _strategyCache.GetOrAdd(type, DetermineStrategy);
    return strategy switch
    {
      InstantiationStrategy.ParameterlessConstructor => CreateViaConstructor<T>(),
      InstantiationStrategy.DefaultArgumentsConstructor => CreateViaDefaultArguments<T>(),
      InstantiationStrategy.UninitializedObject => CreateUninitializedObject<T>(),
      _ => throw new InvalidOperationException($"Unknown instantiation strategy: {strategy}"),
    };
  }

  private static InstantiationStrategy DetermineStrategy(Type type)
  {
    var hasParameterlessConstructor = type.GetConstructors()
      .Any(c => c.IsPublic && c.GetParameters().Length == 0);
    if (hasParameterlessConstructor)
      return InstantiationStrategy.ParameterlessConstructor;
    return DefaultArgumentsConstructorOf(type) is not null
      ? InstantiationStrategy.DefaultArgumentsConstructor
      : InstantiationStrategy.UninitializedObject;
  }

  /// <summary>
  /// The public constructor to call with every argument defaulted, so the
  /// type's property initializers run: the one with the fewest parameters,
  /// skipping a record's copy constructor and any by-ref or pointer parameter.
  /// </summary>
  private static ConstructorInfo? DefaultArgumentsConstructorOf(Type type) =>
    type.GetConstructors()
      .Where(c =>
        c.GetParameters() is var ps
        && !(ps.Length == 1 && ps[0].ParameterType == type)
        && ps.All(p => !p.ParameterType.IsByRef && !p.ParameterType.IsPointer)
      )
      .OrderBy(c => c.GetParameters().Length)
      .FirstOrDefault();

  private static T CreateViaDefaultArguments<T>()
  {
    var factory = (Func<T>)_factoryCache.GetOrAdd(typeof(T), CompileDefaultArgumentsFactory<T>);
    try
    {
      return factory();
    }
    catch (Exception)
    {
      // The constructor rejected default arguments (a null guard, say); fall
      // back to allocating without it from now on.
      _strategyCache[typeof(T)] = InstantiationStrategy.UninitializedObject;
      return CreateUninitializedObject<T>();
    }
  }

  private static Func<T> CompileDefaultArgumentsFactory<T>(Type type)
  {
    var constructor = DefaultArgumentsConstructorOf(type)!;
    var arguments = constructor
      .GetParameters()
      .Select(p => (Expression)Expression.Default(p.ParameterType));
    return Expression.Lambda<Func<T>>(Expression.New(constructor, arguments)).Compile();
  }

  private static T CreateViaConstructor<T>()
  {
    var factory = _factoryCache.GetOrAdd(typeof(T), CompileFactory<T>);
    return ((Func<T>)factory)();
  }

  private static Func<T> CompileFactory<T>(Type type)
  {
    var newExpression = Expression.New(type);
    var lambda = Expression.Lambda<Func<T>>(newExpression);
    return lambda.Compile();
  }

  private static T CreateUninitializedObject<T>()
  {
    try
    {
      var instance = RuntimeHelpers.GetUninitializedObject(typeof(T));
      return (T)instance;
    }
    catch (Exception ex)
    {
      throw new InvalidOperationException(
        $"Failed to create uninitialized object for type '{typeof(T).FullName}'. "
          + "Consider adding a parameterless constructor.",
        ex
      );
    }
  }

  private enum InstantiationStrategy
  {
    ParameterlessConstructor = 0,
    UninitializedObject = 1,
    DefaultArgumentsConstructor = 2,
  }
}
