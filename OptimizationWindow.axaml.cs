using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using LlamaServerLauncher.Models;
using LlamaServerLauncher.Resources;
using LlamaServerLauncher.Services;
using LlamaServerLauncher.ViewModels;

namespace LlamaServerLauncher;

public partial class OptimizationWindow : Window
{
    private OptimizationViewModel? _viewModel;
    private Dictionary<string, DialogGeometry>? _dialogGeometryDict;
    private WindowState _restoreWindowState = WindowState.Normal;

    public DialogGeometry? CapturedGeometry { get; private set; }

    public OptimizationWindow()
    {
        InitializeComponent();
        LayoutGrid.SizeChanged += (_, e) =>
        {
            var columns = LayoutGrid.ColumnDefinitions;
            columns[0].MaxWidth = Math.Max(columns[0].MinWidth,
                e.NewSize.Width - columns[1].Width.Value - columns[2].MinWidth);
        };
    }

    public void RestoreAndActivate(Window owner)
    {
        if (WindowState == WindowState.Minimized)
            WindowState = _restoreWindowState;
        if (!IsVisible)
            Show(owner);
        Activate();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && WindowState != WindowState.Minimized)
            _restoreWindowState = WindowState;
    }

    public void SetViewModel(OptimizationViewModel vm, Dictionary<string, DialogGeometry>? dialogGeometryDict = null)
    {
        _viewModel = vm;
        _dialogGeometryDict = dialogGeometryDict;
        DataContext = vm;
        vm.RequestClose += Close;
        if (dialogGeometryDict != null)
        {
            DialogPositionHelper.ApplySavedGeometry(this, dialogGeometryDict, "Optimization");
            if (dialogGeometryDict.TryGetValue("Optimization", out var geometry)
                && geometry.SettingsWidth is double width && double.IsFinite(width) && width > 0)
                LayoutGrid.ColumnDefinitions[0].Width = new GridLength(width);
        }
    }

    private void ShowExpandedSettings(object? sender, RoutedEventArgs e)
    {
        if (sender is Expander section)
            section.BringIntoView(new Rect(0, 0, section.Bounds.Width,
                Math.Min(section.Bounds.Height, SettingsScroll.Viewport.Height)));
    }

    private async void OpenGuideClick(object? sender, RoutedEventArgs e)
    {
        await MarkdownViewerWindow.ShowAsync(this, LoadGuide(), LocalizedStrings.Instance.OptGuideTitle, _dialogGeometryDict);
    }

    private static string LoadGuide()
    {
        bool ru = LocalizedStrings.CurrentCulture.TwoLetterISOLanguageName == "ru";
        var uri = new Uri($"avares://LlamaServerLauncher/Resources/Docs/optimization-guide.{(ru ? "ru" : "en")}.md");
        try
        {
            using var stream = AssetLoader.Open(uri);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex)
        {
            return $"```\n{ex.Message}\n```";
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F1 && e.KeyModifiers == KeyModifiers.None)
        {
            OpenGuideClick(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        CapturedGeometry = new DialogGeometry
        {
            Width = Width,
            Height = Height,
            Left = Position.X,
            Top = Position.Y,
            SettingsWidth = LayoutGrid.ColumnDefinitions[0].Width.Value
        };

        _viewModel?.Cancel();

        base.OnClosing(e);
    }
}
