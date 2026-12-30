using Avalonia.Controls;
using Avalonia.Input;

namespace LabelStudio;

public sealed partial class MainWindow
{
    void ConnectEditorEvents()
    {
        models.SelectionChanged += (_, _) =>
        {
            if (loading || models.SelectedItem is not PrinterProfile selected)
                return;
            PushUndo();
            document.ModelId = selected.Id;
            document.HeightMm = Math.Clamp(document.HeightMm, 4, selected.MaxHeightMm);
            document.Density = Math.Min(document.Density, selected.DensityMax);
            FitObjects();
            RefreshDocument();
            Changed();
        };
        void ResizeLabel(object? s, NumericUpDownValueChangedEventArgs e)
        {
            if (loading)
                return;
            PushUndo();
            if (document.CableFlag)
            {
                var oldBackStart = document.BackFlagStartMm;
                var flagMm = (double)(length.Value ?? 20);
                var nextTotal = Math.Clamp(document.RoundUpToDots(2 * flagMm + document.CableWrapMm), document.MinTotalLengthMm, 300);
                document.LengthMm = nextTotal;
                if (!document.CableFlagMirror)
                {
                    var delta = document.BackFlagStartMm - oldBackStart;
                    foreach (var o in document.Objects)
                    {
                        if (o.X >= oldBackStart - 0.01)
                            o.X = Math.Clamp(o.X + delta, 0, document.LengthMm - o.Width);
                    }
                }
            }
            else
            {
                document.LengthMm = (double)(length.Value ?? 40);
            }

            document.HeightMm = (double)(height.Value ?? 12);
            FitObjects();
            Changed();
            RefreshInspector();
        }

        length.ValueChanged += ResizeLabel;
        height.ValueChanged += ResizeLabel;
        autoLength.IsCheckedChanged += (_, _) =>
        {
            if (loading)
                return;
            canvas.EndTextEdit();
            PushUndo();
            document.AutoLength = autoLength.IsChecked == true;
            Changed();
            RefreshInspector();
        };
        cableFlag.IsCheckedChanged += (_, _) =>
        {
            if (loading)
                return;
            canvas.EndTextEdit();
            PushUndo();
            if (cableFlag.IsChecked == true)
            {
                var wrap = Math.PI * document.CableDiameterMm;
                var maxFlag = Math.Floor(((300 - wrap) / 2) * 4) / 4;
                var targetFlag = Math.Clamp(document.LengthMm, 10, maxFlag);
                document.CableFlag = true;
                document.CableFlagMirror = true;
                document.LengthMm = Math.Clamp(document.RoundUpToDots(2 * targetFlag + wrap), document.MinTotalLengthMm, 300);
            }
            else
            {
                if (document.CableFlagMirror)
                    document.LengthMm = Math.Clamp(Math.Round(document.FlagLengthMm * 4) / 4, 10, 300);
                document.CableFlag = false;
            }

            FitObjects();
            RefreshDocument();
            Changed();
        };
        cableDiameter.ValueChanged += (_, _) =>
        {
            if (loading)
                return;
            canvas.EndTextEdit();
            PushUndo();
            var oldFlag = document.FlagLengthMm;
            var oldBackStart = document.BackFlagStartMm;
            document.CableDiameterMm = (double)(cableDiameter.Value ?? 6);
            var nextFlag = Math.Clamp(oldFlag, 5, (300 - document.CableWrapMm) / 2);
            document.LengthMm = Math.Clamp(document.RoundUpToDots(2 * nextFlag + document.CableWrapMm), document.MinTotalLengthMm, 300);
            if (!document.CableFlagMirror)
            {
                var delta = document.BackFlagStartMm - oldBackStart;
                foreach (var o in document.Objects)
                {
                    if (o.X >= oldBackStart - 0.01)
                        o.X = Math.Clamp(o.X + delta, 0, document.LengthMm - o.Width);
                }
            }

            FitObjects();
            RefreshDocument();
            Changed();
        };
        cableMirror.IsCheckedChanged += (_, _) =>
        {
            if (loading)
                return;
            canvas.EndTextEdit();
            PushUndo();
            bool nextMirror = cableMirror.IsChecked == true;
            if (!nextMirror && document.CableFlagMirror)
            {
                var offset = document.BackFlagStartMm;
                var clones = new List<LabelObject>(document.Objects.Count);
                foreach (var src in document.Objects)
                {
                    var clone = src.Clone();
                    clone.X = Math.Clamp(src.X + offset, 0, Math.Max(0, document.LengthMm - clone.Width));
                    clones.Add(clone);
                }

                document.CableFlagMirror = false;
                document.Objects.AddRange(clones);
            }
            else if (nextMirror && !document.CableFlagMirror)
            {
                var mid = document.FlagLengthMm + document.CableWrapMm / 2;
                var front = document.Objects.Where(o => o.X + o.Width / 2 <= mid).ToList();
                if (front.Count > 0)
                    document.Objects = front;
                document.CableFlagMirror = true;
                FitObjects();
                canvas.Selected = Math.Min(canvas.Selected, document.Objects.Count - 1);
            }

            RefreshDocument();
            Changed();
        };
        cableCenterLine.IsCheckedChanged += (_, _) =>
        {
            if (loading)
                return;
            canvas.EndTextEdit();
            PushUndo();
            document.CableFlagCenterLine = cableCenterLine.IsChecked == true;
            Changed();
        };
        density.ValueChanged += (_, _) =>
        {
            if (!loading)
            {
                PushUndo();
                document.Density = (int)(density.Value ?? 3);
                Changed();
            }
        };
        gap.ValueChanged += (_, _) =>
        {
            if (!loading)
            {
                PushUndo();
                document.GapMm = (double)(gap.Value ?? 3);
                Changed();
            }
        };
        dieCut.IsCheckedChanged += (_, _) =>
        {
            if (!loading)
            {
                PushUndo();
                document.DieCut = dieCut.IsChecked == true;
                Changed();
            }
        };
        devices.SelectionChanged += (_, _) =>
        {
            if (devices.SelectedItem is not Device d)
                return;
            target.Text = d.Address;
            if (d.Model != null)
                models.SelectedItem = d.Model;
            connections.SelectedIndex = !OperatingSystem.IsLinux() ? 0 : SystemPrinting.IsTarget(d.Address, "auto") ? 4 : d.Address.StartsWith("/dev/") ? 3 : 0;
        };
        target.TextChanged += (_, _) => UpdatePrint();
        connections.SelectionChanged += (_, _) => UpdatePrint();
        print.Click += async (_, _) => await PrintAsync();
    }

    void ConnectWindowEvents()
    {
        KeyDown += async (_, e) =>
        {
            try
            {
                if (EditorShortcuts.HasCommand(e.KeyModifiers))
                {
                    switch (e.Key)
                    {
                        case Key.S:
                            await SaveAsync(e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                            break;
                        case Key.O:
                            await OpenAsync();
                            break;
                        case Key.N:
                            await NewAsync();
                            break;
                        case Key.P:
                            await PrintAsync();
                            break;
                        case Key.Z:
                            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                                Redo();
                            else
                                Undo();
                            break;
                        case Key.Y:
                            Redo();
                            break;
                        case Key.D:
                            Duplicate();
                            break;
                        default:
                            return;
                    }

                    e.Handled = true;
                }
                else if (canvas.IsFocused && e.Key is Key.Delete or Key.Back)
                {
                    Delete();
                    e.Handled = true;
                }
            }
            catch (Exception ex)
            {
                Error(ex);
            }
        };
        Closing += async (_, e) =>
        {
            canvas.EndTextEdit();
            if (closingApproved)
                return;
            if (busy)
            {
                e.Cancel = true;
                status.Text = "Wait for the printer operation to finish before closing.";
                return;
            }

            if (!dirty)
            {
                SaveSettings();
                return;
            }

            e.Cancel = true;
            if (await CanReplace())
            {
                SaveSettings();
                closingApproved = true;
                Close();
            }
        };
    }
}
