namespace JPL.Theme;

public partial class LightColors : ResourceDictionary
{
    public LightColors() => InitializeComponent();
}

public partial class DarkColors : ResourceDictionary
{
    public DarkColors() => InitializeComponent();
}

public partial class Styles : ResourceDictionary
{
    public Styles() => InitializeComponent();
}

/// <summary>
/// Picks light or dark once, at start, and keeps it until the app is opened again.
/// Pages can then use plain StaticResource colours, which are much cheaper in long lists
/// and wide tables than a theme binding on every label.
/// </summary>
public static class Palette
{
    public static bool IsDark { get; private set; }

    public static void Apply(Application app)
    {
        var theme = app.RequestedTheme;
        IsDark = theme == Microsoft.Maui.ApplicationModel.AppTheme.Dark;
        app.UserAppTheme = IsDark
            ? Microsoft.Maui.ApplicationModel.AppTheme.Dark
            : Microsoft.Maui.ApplicationModel.AppTheme.Light;

        var merged = app.Resources.MergedDictionaries;
        merged.Add(new LightColors());
        if (IsDark)
            merged.Add(new DarkColors());
        merged.Add(new Styles());
    }

    /// <summary>A design token from Colors.xaml, for views built in code.</summary>
    public static Color Get(string key)
        => Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Color color
            ? color
            : Colors.Gray;

    public static Style? GetStyle(string key)
        => Application.Current?.Resources.TryGetValue(key, out var value) == true ? value as Style : null;
}
