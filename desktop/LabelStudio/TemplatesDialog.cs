using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace LabelStudio;

public sealed class TemplatesDialog : Window
{
    private readonly LabelDocument currentDocument;
    private readonly string? userDirectory;
    private readonly ListBox list = new() { Name = "TemplateList", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Image preview = new() { MaxHeight = 170, Stretch = Stretch.Uniform };
    private readonly TextBlock previewTitle = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Brush(UiTheme.Ink) };
    private readonly TextBlock previewMeta = new() { FontSize = 12, Foreground = Brush(UiTheme.Muted), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock previewStatus = new() { FontSize = 12, Foreground = Brush(UiTheme.Muted), TextWrapping = TextWrapping.Wrap };
    private readonly TextBox saveName = new() { Name = "TemplateNameInput", Watermark = "Template name…", MinWidth = 180 };
    private readonly Button deleteButton = new() { Content = "Delete", IsEnabled = false };
    private readonly Button useButton = new() { Content = "Use template", Background = Brush(UiTheme.Accent), Foreground = Brushes.White, Padding = new Thickness(16, 8) };

    private List<LabelTemplate> templates = [];
    private Bitmap? previewBitmap;

    public LabelTemplate? SelectedTemplate
    {
        get; private set;
    }

    public TemplatesDialog(LabelDocument currentDocument, string? userDirectory = null)
    {
        this.currentDocument = currentDocument;
        this.userDirectory = userDirectory;

        Title = "Templates";
        Width = 780;
        Height = 540;
        MinWidth = 680;
        MinHeight = 460;
        Background = Brush(UiTheme.ChromeBg);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var saveBtn = new Button { Content = "Save current as template" };
        saveBtn.Click += (_, _) => SaveCurrentTemplate();
        deleteButton.Click += (_, _) => DeleteSelectedTemplate();

        var cancelBtn = new Button { Content = "Cancel" };
        cancelBtn.Click += (_, _) => Close();
        useButton.Click += (_, _) => ConfirmSelection();

        list.SelectionChanged += (_, _) => UpdatePreview();
        list.DoubleTapped += (_, _) => ConfirmSelection();

        var leftCard = new Border
        {
            Background = Brushes.White,
            BorderBrush = Brush(UiTheme.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12),
            Child = list
        };

        var previewFrame = new Border
        {
            Background = Brush(UiTheme.CanvasBg),
            BorderBrush = Brush(UiTheme.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(16),
            MinHeight = 190,
            Child = preview
        };

        var rightCard = new Border
        {
            Background = Brushes.White,
            BorderBrush = Brush(UiTheme.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    previewTitle,
                    previewMeta,
                    previewFrame,
                    new Separator { Background = Brush(UiTheme.Border) },
                    new TextBlock { Text = "SAVE CURRENT LABEL", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brush(UiTheme.Subtle) },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Children = { saveName, saveBtn }
                    },
                    previewStatus
                }
            }
        };

        var columns = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("300,*"),
            ColumnSpacing = 16
        };
        columns.Children.Add(leftCard);
        Grid.SetColumn(rightCard, 1);
        columns.Children.Add(rightCard);

        var footer = new DockPanel();
        var rightActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { cancelBtn, useButton }
        };
        DockPanel.SetDock(rightActions, Dock.Right);
        footer.Children.Add(rightActions);
        footer.Children.Add(deleteButton);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            RowSpacing = 14,
            Margin = new Thickness(20)
        };
        root.Children.Add(columns);
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);
        Content = root;

        Closed += (_, _) => previewBitmap?.Dispose();
        ReloadTemplates();
    }

    private void ReloadTemplates(string? selectId = null)
    {
        templates = TemplateStore.LoadAll(userDirectory);
        var profile = currentDocument.Profile;
        var rows = templates.Select(t => BuildRow(t, profile)).ToArray();
        list.ItemsSource = rows;
        int idx = selectId != null ? templates.FindIndex(t => t.Id == selectId) : 0;
        list.SelectedIndex = idx >= 0 ? idx : (rows.Length > 0 ? 0 : -1);
        UpdatePreview();
    }

    private static ListBoxItem BuildRow(LabelTemplate template, PrinterProfile profile)
    {
        bool fits = template.Document.HeightMm <= profile.MaxHeightMm;
        var badge = new Border
        {
            Background = Brush(fits ? UiTheme.AccentSoft : UiTheme.SectionBg),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock
            {
                Text = fits ? $"Fits {profile.Name}" : $"Scales to {profile.MaxHeightMm:0.#} mm",
                FontSize = 11,
                Foreground = Brush(fits ? UiTheme.AccentText : UiTheme.Subtle)
            }
        };

        var panel = new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock
                {
                    Text = $"{template.Name}  ·  {template.Category}",
                    FontWeight = FontWeight.SemiBold,
                    FontSize = 13,
                    Foreground = Brush(UiTheme.Ink)
                },
                new TextBlock
                {
                    Text = template.Description,
                    FontSize = 11,
                    Foreground = Brush(UiTheme.Subtle),
                    TextWrapping = TextWrapping.Wrap
                },
                badge
            }
        };

        return new ListBoxItem { Tag = template, Content = panel, Padding = new Thickness(8, 6) };
    }

    private LabelTemplate? CurrentTemplate => (list.SelectedItem as ListBoxItem)?.Tag as LabelTemplate;

    private void UpdatePreview()
    {
        var chosen = CurrentTemplate;
        useButton.IsEnabled = chosen != null;
        deleteButton.IsEnabled = chosen is { BuiltIn: false };
        if (chosen == null)
        {
            previewTitle.Text = "Select a template";
            previewMeta.Text = "";
            preview.Source = null;
            return;
        }

        previewTitle.Text = chosen.Name;
        previewMeta.Text = chosen.Description;

        try
        {
            var adapted = TemplateStore.ApplyToPrinter(chosen.Document, currentDocument.Profile);
            var raster = Rasterizer.Render(adapted);
            var next = new Bitmap(new MemoryStream(raster.PreviewPng()));
            previewBitmap?.Dispose();
            previewBitmap = next;
            preview.Source = previewBitmap;
        }
        catch (Exception ex)
        {
            previewStatus.Text = ex.Message;
            previewStatus.Foreground = Brush(UiTheme.Danger);
        }
    }

    private void SaveCurrentTemplate()
    {
        try
        {
            var savedPath = TemplateStore.SaveUserTemplate(saveName.Text ?? "", currentDocument, userDirectory);
            var savedName = Path.GetFileNameWithoutExtension(savedPath);
            saveName.Text = "";
            previewStatus.Text = $"Saved template \"{savedName}\".";
            previewStatus.Foreground = Brush(UiTheme.Muted);
            ReloadTemplates("user:" + savedName);
        }
        catch (Exception ex)
        {
            previewStatus.Text = ex.Message;
            previewStatus.Foreground = Brush(UiTheme.Danger);
        }
    }

    private void DeleteSelectedTemplate()
    {
        var chosen = CurrentTemplate;
        if (chosen is not { BuiltIn: false, FilePath: string filePath })
            return;
        try
        {
            TemplateStore.DeleteUserTemplate(filePath, userDirectory);
            previewStatus.Text = $"Deleted \"{chosen.Name}\".";
            previewStatus.Foreground = Brush(UiTheme.Muted);
            ReloadTemplates();
        }
        catch (Exception ex)
        {
            previewStatus.Text = ex.Message;
            previewStatus.Foreground = Brush(UiTheme.Danger);
        }
    }

    private void ConfirmSelection()
    {
        var chosen = CurrentTemplate;
        if (chosen == null)
            return;
        SelectedTemplate = chosen;
        Close();
    }

    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
}
