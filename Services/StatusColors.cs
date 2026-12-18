namespace JPL.Services;

public static class StatusColors
{
    public static Color Active => Theme.Palette.Get("Success");
    public static Color Inactive => Theme.Palette.Get("Danger");

    public static Color For(bool isActive) => isActive ? Active : Inactive;
}
