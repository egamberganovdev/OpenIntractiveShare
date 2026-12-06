namespace OpenInteractiveShare.Pc.Services;

public sealed record QualityOption(
    string Name,
    int MaxDimension,
    int InitialQuality,
    int MinQuality,
    int MaxQuality)
{
    public override string ToString() => Name;
}
