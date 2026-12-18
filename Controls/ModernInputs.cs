#if ANDROID
using Android.Content.Res;
using Android.Graphics.Drawables;
using AView = Android.Views.View;
#endif
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;

namespace JPL.Controls;

/// <summary>
/// One look for every input in the app: filled, rounded, thin border, accent ring on focus.
/// Done in the native layer so each Entry, Picker, DatePicker and SearchBar gets it
/// with no extra wrapper views on the pages.
/// </summary>
public static class ModernInputs
{
    private enum Kind { Text, Choice, Date, Search }

    public static void Configure()
    {
        // Two hooks: one on first connect, one after the control repaints its own background.
        foreach (var key in new[] { nameof(IView.Background), "ModernInput" })
        {
            EntryHandler.Mapper.AppendToMapping(key, (h, v) => Apply(h.PlatformView, v, Kind.Text));
            EditorHandler.Mapper.AppendToMapping(key, (h, v) => Apply(h.PlatformView, v, Kind.Text));
            PickerHandler.Mapper.AppendToMapping(key, (h, v) => Apply(h.PlatformView, v, Kind.Choice));
            DatePickerHandler.Mapper.AppendToMapping(key, (h, v) => Apply(h.PlatformView, v, Kind.Date));
            TimePickerHandler.Mapper.AppendToMapping(key, (h, v) => Apply(h.PlatformView, v, Kind.Text));
            SearchBarHandler.Mapper.AppendToMapping(key, (h, v) => Apply(h.PlatformView, v, Kind.Search));
        }
#if WINDOWS
        // Windows prints a picker's title as a heading above the box. Our forms already have a label there,
        // so show the title inside the empty box, as on phones.
        foreach (var key in new[] { nameof(IPicker.Title), nameof(IPicker.TitleColor) })
            PickerHandler.Mapper.AppendToMapping(key, (h, v) =>
            {
                h.PlatformView.HeaderTemplate = null;
                h.PlatformView.Header = null;
                h.PlatformView.PlaceholderText = v.Title;
            });
        // The stock switch reserves 154px for On/Off text we don't show.
        SwitchHandler.Mapper.AppendToMapping("ModernInput", (h, _) => h.PlatformView.MinWidth = 0);
#endif
    }

    /// <summary>A page that sets its own background on an input keeps it.</summary>
    private static bool HasOwnBackground(IView view)
        => view is VisualElement element && element.IsSet(VisualElement.BackgroundColorProperty);

#if ANDROID
    private static void Apply(AView view, IView virtualView, Kind kind)
    {
        if (HasOwnBackground(virtualView) || view.Context is not { } context)
            return;

        GradientDrawable Box(string stroke, double width)
        {
            var box = new GradientDrawable();
            box.SetColor(Theme.Palette.Get("FieldBackground").ToPlatform());
            box.SetCornerRadius(context.ToPixels(12));
            box.SetStroke((int)Math.Round(context.ToPixels(width)), Theme.Palette.Get(stroke).ToPlatform());
            return box;
        }

        var states = new StateListDrawable();
        states.AddState([Android.Resource.Attribute.StateFocused], Box("Secondary", 2));
        states.AddState([], Box("Outline", 1));
        view.Background = states;

        if (kind == Kind.Search)
        {
            // The stock search field draws its own underline inside the box.
            foreach (var name in new[] { "search_plate", "submit_area" })
            {
                var id = context.Resources?.GetIdentifier(name, "id", context.PackageName) ?? 0;
                if (id != 0 && view.FindViewById(id) is { } plate)
                    plate.SetBackgroundColor(Android.Graphics.Color.Transparent);
            }
            return;
        }

        var x = (int)context.ToPixels(14);
        var y = (int)context.ToPixels(10);
        view.SetPadding(x, y, x, y);

        if (kind is not (Kind.Choice or Kind.Date) || view is not Android.Widget.TextView text)
            return;
        var icon = kind == Kind.Choice ? Resource.Drawable.ic_field_chevron : Resource.Drawable.ic_field_calendar;
        text.SetCompoundDrawablesRelativeWithIntrinsicBounds(0, 0, icon, 0);
        if (OperatingSystem.IsAndroidVersionAtLeast(23))
            text.CompoundDrawableTintList = ColorStateList.ValueOf(Theme.Palette.Get("TextSecondary").ToPlatform());
    }
#elif WINDOWS
    private static void Apply(Microsoft.UI.Xaml.FrameworkElement view, IView virtualView, Kind kind)
    {
        if (view is not Microsoft.UI.Xaml.Controls.Control control || HasOwnBackground(virtualView))
            return;

        var fill = Theme.Palette.Get("FieldBackground").ToPlatform();
        var line = Theme.Palette.Get("Outline").ToPlatform();
        var strong = Theme.Palette.Get("OutlineStrong").ToPlatform();
        var accent = Theme.Palette.Get("Secondary").ToPlatform();

        // These keys are what the stock templates read for each state.
        foreach (var prefix in new[] { "TextControl", "ComboBox", "CalendarDatePicker" })
        {
            control.Resources[$"{prefix}Background"] = fill;
            control.Resources[$"{prefix}BackgroundPointerOver"] = fill;
            control.Resources[$"{prefix}BackgroundFocused"] = fill;
            control.Resources[$"{prefix}BackgroundPressed"] = fill;
            control.Resources[$"{prefix}BorderBrush"] = line;
            control.Resources[$"{prefix}BorderBrushPointerOver"] = strong;
            control.Resources[$"{prefix}BorderBrushFocused"] = accent;
            control.Resources[$"{prefix}BorderBrushPressed"] = accent;
        }
        control.Resources["TextControlBorderThemeThicknessFocused"] = new Microsoft.UI.Xaml.Thickness(2);
        control.Resources["ControlCornerRadius"] = new Microsoft.UI.Xaml.CornerRadius(12);
        control.CornerRadius = new Microsoft.UI.Xaml.CornerRadius(12);
        control.Background = fill;
        control.BorderBrush = line;
        control.BorderThickness = new Microsoft.UI.Xaml.Thickness(1);
        control.VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
        if (kind == Kind.Choice)
            control.MinHeight = 48;
        if (kind == Kind.Text)
            control.Padding = new Microsoft.UI.Xaml.Thickness(14, 12, 14, 10);
    }
#elif IOS || MACCATALYST
    private static void Apply(UIKit.UIView view, IView virtualView, Kind kind)
    {
        if (HasOwnBackground(virtualView) || kind == Kind.Search)
            return;
        view.BackgroundColor = Theme.Palette.Get("FieldBackground").ToPlatform();
        view.Layer.CornerRadius = 12;
        view.Layer.BorderWidth = 1;
        view.Layer.BorderColor = Theme.Palette.Get("Outline").ToPlatform().CGColor;
        if (view is not UIKit.UITextField field)
            return;
        field.BorderStyle = UIKit.UITextBorderStyle.None;
        field.LeftView = new UIKit.UIView(new CoreGraphics.CGRect(0, 0, 14, 10));
        field.LeftViewMode = UIKit.UITextFieldViewMode.Always;
    }
#else
    private static void Apply(object view, IView virtualView, Kind kind)
    {
    }
#endif
}
