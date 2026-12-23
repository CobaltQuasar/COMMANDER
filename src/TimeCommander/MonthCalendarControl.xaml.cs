using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TimeCommander
{
    public partial class MonthCalendarControl : UserControl
    {
        private static readonly CultureInfo UsCulture = CultureInfo.GetCultureInfo("en-US");

        private List<AlarmEvent> _alarmEvents = new();
        private List<DayCell> _cells = new();
        private DateOnly _selectedDate = DateOnly.FromDateTime(DateTime.Today);
        private DateOnly _displayMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
        private bool _suppressSelection;
        private bool _loaded;

        public MonthCalendarControl()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                _loaded = true;
                RebuildCells();
            };
        }

        public event EventHandler<DateOnly>? SelectedDateChanged;
        public event EventHandler<DateOnly>? DayActivated;
        public event EventHandler? GoToDateRequested;

        public DateOnly SelectedDate => _selectedDate;

        public DateOnly DisplayMonth => _displayMonth;

        public void SetAlarmEvents(IReadOnlyList<AlarmEvent> events)
        {
            _alarmEvents = new List<AlarmEvent>(events);
            if (_loaded)
            {
                RebuildCells();
            }
        }

        public void GoToToday()
        {
            GoToDate(DateOnly.FromDateTime(DateTime.Today));
        }

        public void GoToDate(DateOnly date)
        {
            _selectedDate = date;
            _displayMonth = new DateOnly(date.Year, date.Month, 1);
            RebuildCells();
            RaiseSelectedDateChanged();
            DaysList.Focus();
        }

        public void ShowMonth(int offset)
        {
            DateOnly nextMonth = new DateOnly(_displayMonth.Year, _displayMonth.Month, 1).AddMonths(offset);
            _displayMonth = nextMonth;
            int day = Math.Min(_selectedDate.Day, DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month));
            _selectedDate = new DateOnly(nextMonth.Year, nextMonth.Month, day);
            RebuildCells();
            RaiseSelectedDateChanged();
            DaysList.Focus();
        }

        public void FocusCalendar()
        {
            DaysList.Focus();
        }

        public void RefreshToday()
        {
            if (_loaded)
            {
                RebuildCells();
            }
        }

        public void RefreshTheme()
        {
            if (_loaded)
            {
                RebuildCells();
            }
        }

        private void RebuildCells()
        {
            DateOnly first = new(_displayMonth.Year, _displayMonth.Month, 1);
            int offset = (int)first.DayOfWeek;
            DateOnly start = first.AddDays(-offset);
            DateOnly today = DateOnly.FromDateTime(DateTime.Today);

            _cells = new List<DayCell>(42);
            for (int i = 0; i < 42; i++)
            {
                DateOnly date = start.AddDays(i);
                int count = 0;
                EventCategory bestCategory = EventCategory.General;
                int bestPriority = 0;

                foreach (AlarmEvent entry in _alarmEvents)
                {
                    if (!AlarmSchedule.OccursOn(entry, date))
                    {
                        continue;
                    }

                    count++;
                    int priority = CategoryPriority(entry.Category);
                    if (priority > bestPriority)
                    {
                        bestPriority = priority;
                        bestCategory = entry.Category;
                    }
                }

                Brush eventBrush = count > 0
                    ? ThemeManager.GetCategoryBrush(bestCategory)
                    : ThemeManager.Status;

                _cells.Add(new DayCell(
                    date,
                    date.Year == first.Year && date.Month == first.Month,
                    date == today,
                    count,
                    eventBrush));
            }

            _suppressSelection = true;
            DaysList.ItemsSource = null;
            DaysList.ItemsSource = _cells;

            int selectedIndex = _cells.FindIndex(cell => cell.Date == _selectedDate);
            if (selectedIndex < 0)
            {
                selectedIndex = 0;
                _selectedDate = _cells[0].Date;
            }

            DaysList.SelectedIndex = selectedIndex;
            _suppressSelection = false;

            MonthLabel.Text = first.ToString("MMMM yyyy", UsCulture);
            UpdateSelectedText();
        }

        private static int CategoryPriority(EventCategory category)
        {
            return category switch
            {
                EventCategory.Health => 5,
                EventCategory.Work => 4,
                EventCategory.Personal => 3,
                EventCategory.Social => 2,
                _ => 1
            };
        }

        private int CountOccurrences(DateOnly date)
        {
            int count = 0;
            foreach (AlarmEvent entry in _alarmEvents)
            {
                if (AlarmSchedule.OccursOn(entry, date))
                {
                    count++;
                }
            }

            return count;
        }

        private void UpdateSelectedText()
        {
            int count = CountOccurrences(_selectedDate);
            SelectedDateText.Text =
                $"{_selectedDate.ToString("dddd, MMMM d, yyyy", UsCulture)}   |   {count} event(s)";
        }

        private void SelectDate(DateOnly date, bool shiftMonth)
        {
            _selectedDate = date;
            bool monthChanged = date.Year != _displayMonth.Year || date.Month != _displayMonth.Month;

            if (shiftMonth && monthChanged)
            {
                _displayMonth = new DateOnly(date.Year, date.Month, 1);
                RebuildCells();
            }
            else
            {
                int index = _cells.FindIndex(cell => cell.Date == date);
                if (index >= 0)
                {
                    _suppressSelection = true;
                    DaysList.SelectedIndex = index;
                    _suppressSelection = false;
                    DaysList.ScrollIntoView(DaysList.SelectedItem);
                }

                UpdateSelectedText();
            }

            RaiseSelectedDateChanged();
        }

        private void RaiseSelectedDateChanged()
        {
            SelectedDateChanged?.Invoke(this, _selectedDate);
        }

        private void ActivateSelected()
        {
            DayActivated?.Invoke(this, _selectedDate);
        }

        private void PrevMonthButton_Click(object sender, RoutedEventArgs e)
        {
            ShowMonth(-1);
        }

        private void NextMonthButton_Click(object sender, RoutedEventArgs e)
        {
            ShowMonth(1);
        }

        private void TodayButton_Click(object sender, RoutedEventArgs e)
        {
            GoToToday();
        }

        private void GoButton_Click(object sender, RoutedEventArgs e)
        {
            GoToDateRequested?.Invoke(this, EventArgs.Empty);
        }

        private void DaysList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelection)
            {
                return;
            }

            if (DaysList.SelectedItem is DayCell cell && cell.Date != _selectedDate)
            {
                _selectedDate = cell.Date;
                UpdateSelectedText();
                RaiseSelectedDateChanged();
            }
        }

        private void DaysList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            while (source != null && source is not ListBoxItem)
            {
                source = VisualTreeHelper.GetParent(source);
            }

            if (source is ListBoxItem)
            {
                ActivateSelected();
            }
        }

        private void DaysList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Left:
                    SelectDate(_selectedDate.AddDays(-1), shiftMonth: true);
                    e.Handled = true;
                    break;
                case Key.Right:
                    SelectDate(_selectedDate.AddDays(1), shiftMonth: true);
                    e.Handled = true;
                    break;
                case Key.Up:
                    SelectDate(_selectedDate.AddDays(-7), shiftMonth: true);
                    e.Handled = true;
                    break;
                case Key.Down:
                    SelectDate(_selectedDate.AddDays(7), shiftMonth: true);
                    e.Handled = true;
                    break;
                case Key.PageUp:
                    ShowMonth(-1);
                    e.Handled = true;
                    break;
                case Key.PageDown:
                    ShowMonth(1);
                    e.Handled = true;
                    break;
                case Key.Home:
                    SelectDate(new DateOnly(_displayMonth.Year, _displayMonth.Month, 1), shiftMonth: false);
                    e.Handled = true;
                    break;
                case Key.End:
                    SelectDate(
                        new DateOnly(
                            _displayMonth.Year,
                            _displayMonth.Month,
                            DateTime.DaysInMonth(_displayMonth.Year, _displayMonth.Month)),
                        shiftMonth: false);
                    e.Handled = true;
                    break;
                case Key.T:
                    GoToToday();
                    e.Handled = true;
                    break;
                case Key.G:
                    GoToDateRequested?.Invoke(this, EventArgs.Empty);
                    e.Handled = true;
                    break;
                case Key.Enter:
                case Key.Space:
                    ActivateSelected();
                    e.Handled = true;
                    break;
            }
        }
    }
}
