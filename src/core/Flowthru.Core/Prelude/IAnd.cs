namespace Flowthru.Prelude;

/// <summary>
/// "Is an <typeparamref name="A"/> and a <typeparamref name="B"/>": an
/// intersection type for plain C#, built from declaration-site covariance.
/// </summary>
/// <remarks>
/// <para>
/// <b>The encoding ("diagonal covariance").</b> A type <c>X</c> implements
/// <c>IAnd&lt;X, X&gt;</c> once, over itself. Because both slots are
/// covariant, <c>X</c> then converts to <c>IAnd&lt;A, B&gt;</c> exactly when
/// <c>X</c> converts to <c>A</c> and to <c>B</c>, and nesting
/// (<c>IAnd&lt;A, IAnd&lt;B, C&gt;&gt;</c>) gives any number of conjuncts.
/// That yields one nameable type a <c>switch</c> expression's arms can be
/// target-typed to, so each arm, whatever its concrete type, compiles exactly
/// when it has every capability required. C# offers no other route to this:
/// a generic parameter constrained to several interfaces can't be inferred
/// from arms of different types, and user-defined conversions can't target
/// interfaces.
/// </para>
/// <para>
/// <b>Not commutative.</b> <c>IAnd&lt;A, B&gt;</c> and <c>IAnd&lt;B, A&gt;</c>
/// are different types. Callers that build a requirement by wrapping one
/// conjunct at a time keep the order internal, so the people writing the
/// requirement never see it.
/// </para>
/// <para>
/// <b>Soundness.</b> <see cref="Left"/> and <see cref="Right"/> must return
/// genuine values of each slot's type, so a type can't claim a conjunct it
/// doesn't have by implementing the interface over another type. Base types
/// that implement it for their derived types return an abstract self member
/// rather than casting <c>this</c>, so a derived type that names a different
/// self type still hands back a real one.
/// </para>
/// <para>
/// <b>Prior art.</b> Languages with first-class intersections:
/// Scala 3 (<see href="https://docs.scala-lang.org/scala3/reference/new-types/intersection-types.html">intersection types</see>)
/// and TypeScript; Java has them in bounds and casts only
/// (<see href="https://docs.oracle.com/javase/specs/jls/se21/html/jls-4.html#jls-4.9">JLS §4.9</see>).
/// Rust accepts <c>T: A + B</c> as a bound but rejects <c>dyn A + B</c>
/// (<see href="https://doc.rust-lang.org/reference/types/trait-object.html">trait objects</see>);
/// Haskell composes constraints with
/// <see href="https://downloads.haskell.org/ghc/latest/docs/users_guide/exts/constraint_kind.html">ConstraintKinds</see>;
/// LanguageExt stacks <c>Has</c> constraints on one carrier type
/// (<see href="https://github.com/louthy/language-ext/blob/main/LanguageExt.Core/Traits/Has/Has.Trait.cs">Has</see>).
/// For C#, intersection types have been asked for and never championed:
/// csharplang discussions
/// <see href="https://github.com/dotnet/csharplang/discussions/228">#228</see>,
/// <see href="https://github.com/dotnet/csharplang/discussions/399">#399</see> and
/// <see href="https://github.com/dotnet/csharplang/discussions/4628">#4628</see>,
/// and issues
/// <see href="https://github.com/dotnet/csharplang/issues/110">#110</see> (type classes) and
/// <see href="https://github.com/dotnet/csharplang/issues/5497">#5497</see> (roles).
/// We found no prior description of the diagonal encoding itself; treat it
/// as unreviewed outside this project.
/// </para>
/// </remarks>
/// <typeparam name="A">The first conjunct.</typeparam>
/// <typeparam name="B">The second conjunct.</typeparam>
public interface IAnd<out A, out B>
{
  /// <summary>This value as its first conjunct.</summary>
  A Left { get; }

  /// <summary>This value as its second conjunct.</summary>
  B Right { get; }
}
