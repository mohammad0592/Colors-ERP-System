namespace Colors.Domain.Enums;

/// <summary>
/// How a quality sample's cut, or how solid it is, was judged (specification section
/// 19.46). Acceptable and Good pass; Bad fails the sample.
/// </summary>
public enum SampleGrade
{
    Bad = 1,
    Acceptable = 2,
    Good = 3,
}
