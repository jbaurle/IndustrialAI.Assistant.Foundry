using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.Configuration;

namespace IndustrialAI.Assistant.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .Build();

        // Agent runs with tool calls and File Search take 20 to 60 seconds.
        var http = new HttpClient
        {
            BaseAddress = new Uri(config["Api:BaseUrl"] ?? throw new InvalidDataException("Api:BaseUrl is missing in appsettings.json.")),
            Timeout = TimeSpan.FromSeconds(int.TryParse(config["Api:TimeoutSeconds"], out var seconds) ? seconds : 120)
        };

        var viewModel = new MainViewModel(new DiagnosticsClient(http), http.Timeout);
        viewModel.PropertyChanged += OnViewModelPropertyChanged;

        DataContext = viewModel;
    }

    // A new answer opens at the end of the document, so scroll back to the top once it is rendered.
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Answer))
        {
            Dispatcher.BeginInvoke(() => FindScrollViewer(AnswerViewer)?.ScrollToHome(), DispatcherPriority.Loaded);
        }
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);

            if (child is ScrollViewer scrollViewer)
            {
                return scrollViewer;
            }

            if (FindScrollViewer(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
