using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    internal static string? NewBuildingNameError(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Enter a building name.";
        if (name.EndsWith('.') || name.EndsWith(' ')) return "Remove the final dot or space.";
        if (name.Any(char.IsControl)) return "Remove control characters from the name.";
        const string forbidden = "<>:\"/\\|?*";
        foreach (char character in name)
            if (forbidden.Contains(character)) return $"Remove the character ‘{character}’ from the name.";
        // The game needs room for a four-digit ID, an underscore and the terminating zero.
        if (Encoding.UTF8.GetByteCount(name) + "1000_".Length >= 80)
            return "Shorten the name to 74 UTF-8 bytes or fewer.";
        return null;
    }

    Task<(string Name, bool DisableOriginal)?> AskSaveNameAsync(BuildingLocation source, string suggested)
    {
        var dialog = new Window
        {
            Name = "SaveBuildingDialog", Title = source.IsNew ? "Save building" : "Save building as", Width = 420,
            SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        EditorTheme.Apply(dialog);
        var name = new TextBox
        {
            Name = "SaveBuildingName", Watermark = "Building name",
            Text = string.IsNullOrWhiteSpace(suggested) && !source.IsNew ? source.DisplayName : suggested,
            MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center,
        };
        var error = EditorControls.Caption("");
        error.Foreground = EditorTheme.ErrorText;
        var fields = EditorControls.Vertical(name, error);
        CheckBox? disableOriginal = null;
        if (source.Source is BuildingSource.Native or BuildingSource.Workshop)
        {
            disableOriginal = new CheckBox
            {
                Name = "DisableOriginal", Content = "Disable original", IsChecked = true,
            };
            fields.Children.Add(disableOriginal);
        }

        var cancel = EditorControls.Button("Cancel", dialog.Close);
        cancel.IsCancel = true;
        var save = EditorControls.PrimaryButton("Save", () =>
        {
            var value = name.Text ?? "";
            if (NewBuildingNameError(value) == null)
                dialog.Close((value, disableOriginal?.IsChecked == true));
        });
        save.Name = "ConfirmSaveBuilding";
        save.IsDefault = true;
        void Validate()
        {
            var problem = NewBuildingNameError(name.Text ?? "");
            error.Text = problem;
            error.IsVisible = problem != null;
            save.IsEnabled = problem == null;
        }
        name.TextChanged += (_, _) => Validate();
        Validate();

        var actions = EditorControls.Horizontal(cancel, save);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        foreach (var button in new[] { cancel, save })
        {
            button.MinWidth = 92;
            button.MinHeight = 34;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
        }
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children = { EditorControls.Card(fields, "Building name"), actions },
        };
        dialog.Opened += (_, _) =>
        {
            name.Focus();
            name.SelectAll();
        };
        return dialog.ShowDialog<(string Name, bool DisableOriginal)?>(this);
    }
}
