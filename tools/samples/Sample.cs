namespace Sample;

/// <summary>
/// A calculator at column zero (file-scoped namespace).
/// </summary>
public class Calculator
{
    /// <summary>
    /// Adds two numbers and returns the <see cref="int"/> result.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The sum of <paramref name="a"/> and <paramref name="b"/>.</returns>
    /// <exception cref="System.OverflowException">When the sum overflows.</exception>
    public int Add(int a, int b) => checked(a + b);

    /// <inheritdoc/>
    public override string ToString() => "Calculator";

    // An ordinary comment that must stay visible.
    //// Four slashes: not a doc comment, must stay visible.
    public int Value { get; set; }

    /// <summary>Single-line summary.</summary>
    public void Reset()
    {
        var s = "/// not a comment, mid-line";
        Value = 0;
    }
}
