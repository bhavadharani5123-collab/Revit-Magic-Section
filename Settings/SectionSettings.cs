namespace MagicSection.Settings;

public sealed class SectionSettings
{
    public string SectionName { get; set; } = "Magic Section";
    public string SectionFamilyType { get; set; } = "Building Section";
    public string Orientation { get; set; } = "Automatic";
    public double MarginMm { get; set; } = 300;
    public double DepthMm { get; set; } = 1500;
    public bool ActivateCreatedView { get; set; } = true;
    public bool ReplaceExistingSection { get; set; } = true;
    public bool FollowEnrolledSectionGeometry { get; set; } = true;
    public bool PreserveVisibilityGraphics { get; set; } = true;
    public bool ClosePreviousView { get; set; } = true;
    public bool ShowSuccessDialog { get; set; } = false;
}
