namespace Proofmark.Cel.Tests.Oracle;

/// <summary>Fixed xorshift32 sequence so each seed picks the same grammar alternatives on every runtime.</summary>
internal sealed class SampleSequence(int seed)
{
    // Spread adjacent test case numbers before taking the first sample.
    private uint _state = unchecked(((uint)seed + 1) * 2654435769u);

    public int Next(int count)
    {
        _state ^= _state << 13;
        _state ^= _state >> 17;
        _state ^= _state << 5;
        return (int)(((ulong)_state * (uint)count) >> 32);
    }

    public int Next(int min, int max) => min + Next(max - min);
}
