using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System;
using System.Collections.Specialized;
using System.Linq;
using VideoToText.Avalonia.ViewModels;

namespace VideoToText.Avalonia.Views;

public partial class MainWindow : Window
{
    private bool m_closeAfterShutdown;
    private bool m_isClosing;
    private MainWindowViewModel? m_subscribedViewModel;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
        DataContextChanged += OnDataContextChanged;
        Opened += OnWindowOpened;
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            _ = vm.CheckForUpdatesSilentlyAsync();
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (m_subscribedViewModel != null)
        {
            m_subscribedViewModel.Logs.CollectionChanged -= OnLogsCollectionChanged;
            m_subscribedViewModel.RequestAppShutdown = null;
            m_subscribedViewModel = null;
        }

        if (DataContext is MainWindowViewModel vm)
        {
            Width = Math.Max(MinWidth, vm.WindowWidth);
            Height = Math.Max(MinHeight, vm.WindowHeight);
            vm.Logs.CollectionChanged += OnLogsCollectionChanged;
            vm.RequestAppShutdown = () => Dispatcher.UIThread.Post(Close);
            m_subscribedViewModel = vm;
        }
    }

    private void OnLogsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && LogsListBox?.ItemCount > 0)
        {
            LogsListBox.ScrollIntoView(LogsListBox.ItemCount - 1);
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (e.Data.Contains(DataFormats.Files))
        {
            e.DragEffects = DragDropEffects.Copy;
            DragOverlay.IsVisible = true;
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
            DragOverlay.IsVisible = false;
        }
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        DragOverlay.IsVisible = false;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        DragOverlay.IsVisible = false;
        if (DataContext is not MainWindowViewModel vm) return;
        var items = e.Data.GetFiles();
        if (items == null) return;

        var paths = items
            .Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Cast<string>()
            .ToArray();

        if (paths.Length > 0)
        {
            vm.AddPathsToQueue(paths);
        }
    }

    public async void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var topLevel = GetTopLevel(this);
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "변환할 영상·녹음 파일 선택",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("미디어 파일") { Patterns = MainWindowViewModel.SupportedMediaPatterns.ToArray() }
            }
        });

        if (files.Any() && DataContext is MainWindowViewModel vm)
        {
            var paths = files.Select(f => f.Path.LocalPath);
            vm.AddPathsToQueue(paths);
        }
    }

    public async void OnBrowseOutputClick(object sender, RoutedEventArgs e)
    {
        var topLevel = GetTopLevel(this);
        if (topLevel == null) return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "자막 저장 폴더 선택",
            AllowMultiple = false
        });

        if (folders.Any() && DataContext is MainWindowViewModel vm)
        {
            vm.OutputPath = folders[0].Path.LocalPath;
            vm.Status = "출력 폴더 설정됨: " + vm.OutputPath;
        }
    }

    public async void OnImportLocalModelClick(object sender, RoutedEventArgs e)
    {
        var topLevel = GetTopLevel(this);
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "로컬 Whisper GGML 모델(.bin) 선택",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Whisper GGML 모델") { Patterns = new[] { "*.bin" } }
            }
        });

        if (files.Any() && DataContext is MainWindowViewModel vm)
        {
            vm.ImportLocalModel(files[0].Path.LocalPath);
        }
    }

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (m_closeAfterShutdown || DataContext is not MainWindowViewModel vm) return;
        if (m_isClosing)
        {
            e.Cancel = true;
            return;
        }

        e.Cancel = true;
        m_isClosing = true;
        vm.WindowWidth = Width;
        vm.WindowHeight = Height;
        await vm.ShutdownAsync();
        m_closeAfterShutdown = true;
        Close();
    }
}
