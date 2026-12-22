using System.Collections.Concurrent;

namespace Proofmark.Testing;

/// <summary>
/// The projections claims compare and describe values through, by exact type: <see cref="ClaimEquality"/> and
/// <see cref="Notation"/> replace a value of a registered type with what its projection gives, at every level of a
/// value. Generated code registers each <see cref="ProofmarkProjectionAttribute"/> method when the test assembly loads.
/// </summary>
public static class ClaimProjections
{
    private static readonly ConcurrentDictionary<Type, Func<object, object?>> Projections = new();

    /// <summary>Compares and describes each <typeparamref name="T"/> as what <paramref name="projection"/> gives.</summary>
    /// <typeparam name="T">The type projected; a value is projected when its runtime type is exactly this.</typeparam>
    /// <param name="projection">What a value is compared and described as.</param>
    public static void Register<T>(Func<T, object?> projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        Projections[typeof(T)] = value => projection((T)value);
    }

    /// <summary>The value as claims compare it: its projection when its type has one, else the value itself.</summary>
    /// <param name="value">The value.</param>
    /// <returns>What the value is compared and described as.</returns>
    public static object? Project(object? value) =>
        value is not null && Projections.TryGetValue(value.GetType(), out var projection) ? projection(value) : value;
}
