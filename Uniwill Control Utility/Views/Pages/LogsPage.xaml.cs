using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// The app log, live and searchable. While the page is shown it is attached to
    /// <see cref="LogStream"/>: it starts from the session's entries so far and then receives
    /// each new one, so nothing polls the file.
    /// </summary>
    public partial class LogsPage : Page
    {
        private readonly ObservableCollection<LogLine> _lines = new();
        private readonly ListCollectionView _view;
        private readonly Action<LogLine> _onLine;
        private string _search = "";

        public LogsPage()
        {
            InitializeComponent();

            _view = new ListCollectionView(_lines) { Filter = Matches };
            LinesList.ItemsSource = _view;

            // The stream calls this on the logging thread; the list lives on this one.
            _onLine = line => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Append(line));
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            _lines.Clear();
            foreach (LogLine line in LogStream.Instance.Attach(_onLine))
                _lines.Add(line);

            ScrollToEnd();
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e) => LogStream.Instance.Detach(_onLine);

        private void Append(LogLine line)
        {
            bool follow = IsAtEnd();

            _lines.Add(line);
            if (_lines.Count > LogStream.Capacity)
                _lines.RemoveAt(0);

            if (follow)
                ScrollToEnd();
        }

        private bool Matches(object item) =>
            _search.Length == 0 || ((LogLine)item).Text.Contains(_search, StringComparison.OrdinalIgnoreCase);

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _search = SearchBox.Text.Trim();
            _view.Refresh();
            ScrollToEnd();
        }

        /// <summary>Ctrl+C copies the selected entries in log order.</summary>
        private void CopySelection(object sender, ExecutedRoutedEventArgs e)
        {
            var selected = LinesList.SelectedItems.Cast<LogLine>().OrderBy(_lines.IndexOf).Select(line => line.Text);
            string text = string.Join(Environment.NewLine, selected);
            if (text.Length > 0)
                Clipboard.SetText(text);
        }

        private bool IsAtEnd() =>
            FindScrollViewer(LinesList) is not { } scroll || scroll.VerticalOffset >= scroll.ScrollableHeight - 1;

        private void ScrollToEnd()
        {
            if (_view.Count > 0)
                LinesList.ScrollIntoView(_view.GetItemAt(_view.Count - 1));
        }

        private static ScrollViewer? FindScrollViewer(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is ScrollViewer scroll)
                    return scroll;
                if (FindScrollViewer(child) is { } nested)
                    return nested;
            }

            return null;
        }
    }
}
