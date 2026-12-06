namespace Colors.Domain.Enums;

/// <summary>
/// A quality sample's colour (specification section 19.46): one pure colour passes; a
/// mixed colour — the last colour still running through — fails the sample.
/// </summary>
public enum SampleColour
{
    PureColor = 1,
    MixColor = 2,
}
