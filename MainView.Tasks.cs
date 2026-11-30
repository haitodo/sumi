using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace sumi
{
    public sealed partial class MainView : UserControl, IDisposable
    {
        private void OnTaskChanged(string noteId)
        {
            var note = noteId == MemoStorage.CurrentNoteId ? MemoStorage.CurrentNote : MemoStorage.Notes.Find(n => n.Id == noteId);
            if (note == null) return;
            note.UncompletedTaskCount = note.Tasks.Count(t => !t.IsCompleted);
            note.JustDoItTaskCount = note.Tasks.Count(t => t.IsJustDoIt);
            _dirtyTasks[note] = ++_taskRevision;
            _taskSaveScheduler.Schedule();
        }

        private static List<TaskItem> SnapshotTasks(NoteData note) =>
            note.Tasks.Select(t => new TaskItem
            {
                Id = t.Id,
                Title = t.Title,
                IsCompleted = t.IsCompleted,
                IsJustDoIt = t.IsJustDoIt,
                CreatedAt = t.CreatedAt
            }).ToList();

        private async Task SaveDirtyTasksAsync()
        {
            foreach (var (note, revision) in _dirtyTasks.ToArray())
            {
                if (_disposedValue) return;
                bool saved = await MemoStorage.SaveTasksAtomicAsync(note.Id, SnapshotTasks(note));
                if (saved && _dirtyTasks.GetValueOrDefault(note) == revision)
                    _dirtyTasks.Remove(note);
            }
            if (_disposedValue) return;

            // Refresh UI list if visible
            this.DispatcherQueue.TryEnqueue(() =>
            {
                if (SidebarSplitView != null && SidebarSplitView.IsPaneOpen)
                {
                    if (_currentSidebarView == SidebarView.Notes)
                    {
                        PopulateSidebarNotesList(SidebarNoteSearchBox.Text);
                    }
                    else if (_currentSidebarView == SidebarView.AllTasks)
                    {
                        PopulateAllTasks();
                    }
                    else if (_currentSidebarView == SidebarView.JustDoIt)
                    {
                        PopulateJustDoItTasks();
                    }
                }
                if (RightSidebarSplitView != null && RightSidebarSplitView.IsPaneOpen)
                {
                    if (_currentRightSidebarView == SidebarView.Notes)
                    {
                        PopulateRightSidebarNotesList(RightSidebarNoteSearchBox.Text);
                    }
                    else if (_currentRightSidebarView == SidebarView.AllTasks)
                    {
                        PopulateRightAllTasks();
                    }
                    else if (_currentRightSidebarView == SidebarView.JustDoIt)
                    {
                        PopulateJustDoItTasks();
                    }
                }
            });
        }

        private void PopulateCurrentTasks()
        {
            PopulateCurrentTasks(CurrentTasksListView);
        }

        private void PopulateCurrentTasks(ItemsControl? tasksListView)
        {
            if (tasksListView == null) return;
            var currentNote = MemoStorage.CurrentNote;

            if (currentNote != null)
            {
                MemoStorage.LoadTasksForNoteSync(currentNote);
                if (tasksListView != null)
                {
                    if (tasksListView.ItemsSource != currentNote.Tasks)
                    {
                        tasksListView.ItemsSource = currentNote.Tasks;
                    }
                }
            }
            else
            {
                if (tasksListView != null && tasksListView.ItemsSource != null)
                {
                    tasksListView.ItemsSource = null;
                }
            }
        }

        private void PopulateAllTasks()
        {
            PopulateAllTasks(AllTasksGroupsControl);
        }

        private void PopulateAllTasks(ItemsControl? groupsControl)
        {
            if (groupsControl == null) return;
            var groups = new List<AllTasksGroupViewModel>();
            foreach (var note in MemoStorage.Notes)
            {
                if (note.UncompletedTaskCount == 0) continue;
                MemoStorage.LoadTasksForNoteSync(note);
                var uncompletedTasks = new ObservableCollection<TaskItemViewModel>();
                lock (note.Tasks)
                {
                    foreach (var t in note.Tasks)
                    {
                        if (!t.IsCompleted)
                        {
                            uncompletedTasks.Add(t);
                        }
                    }
                }
                if (uncompletedTasks.Count > 0)
                {
                    groups.Add(new AllTasksGroupViewModel(note.Id, note.Title, uncompletedTasks));
                }
            }

            if (groupsControl != null)
            {
                var currentList = groupsControl.ItemsSource as List<AllTasksGroupViewModel>;
                if (!AreAllTasksGroupsEqual(currentList, groups))
                {
                    groupsControl.ItemsSource = null;
                    groupsControl.ItemsSource = groups;
                }
            }
        }

        private void PopulateRightCurrentTasks()
        {
            PopulateCurrentTasks(RightCurrentTasksListView);
        }

        private void PopulateRightAllTasks()
        {
            PopulateAllTasks(RightAllTasksGroupsControl);
        }

        private void PopulateJustDoItTasks()
        {
            var groups = new List<AllTasksGroupViewModel>();
            foreach (var note in MemoStorage.Notes)
            {
                if (note.JustDoItTaskCount == 0) continue;
                MemoStorage.LoadTasksForNoteSync(note);
                var justDoItTasks = new ObservableCollection<TaskItemViewModel>();
                lock (note.Tasks)
                {
                    foreach (var t in note.Tasks)
                    {
                        if (t.IsJustDoIt)
                        {
                            justDoItTasks.Add(t);
                        }
                    }
                }
                if (justDoItTasks.Count > 0)
                {
                    groups.Add(new AllTasksGroupViewModel(note.Id, note.Title, justDoItTasks));
                }
            }

            if (JustDoItTasksGroupsControl != null)
            {
                var currentList = JustDoItTasksGroupsControl.ItemsSource as List<AllTasksGroupViewModel>;
                if (!AreAllTasksGroupsEqual(currentList, groups))
                {
                    JustDoItTasksGroupsControl.ItemsSource = null;
                    JustDoItTasksGroupsControl.ItemsSource = groups;
                }
            }

            if (LeftJustDoItTasksGroupsControl != null)
            {
                var currentList = LeftJustDoItTasksGroupsControl.ItemsSource as List<AllTasksGroupViewModel>;
                if (!AreAllTasksGroupsEqual(currentList, groups))
                {
                    LeftJustDoItTasksGroupsControl.ItemsSource = null;
                    LeftJustDoItTasksGroupsControl.ItemsSource = groups;
                }
            }
        }

        private void AddTaskBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                AddTaskFromTextBox(AddTaskBox);
                e.Handled = true;
            }
        }

        private void RightAddTaskBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                AddTaskFromTextBox(RightAddTaskBox);
                e.Handled = true;
            }
        }

        private void AddTaskFromTextBox(TextBox taskTextBox)
        {
            string text = taskTextBox.Text.Trim();
            if (string.IsNullOrEmpty(text)) return;

            var currentNote = MemoStorage.CurrentNote;
            if (currentNote == null) return;

            MemoStorage.LoadTasksForNoteSync(currentNote);
            var newTask = new TaskItemViewModel(
                Guid.NewGuid().ToString(),
                currentNote.Id,
                text,
                false,
                DateTime.UtcNow,
                () => OnTaskChanged(currentNote.Id)
            );
            lock (currentNote.Tasks)
            {
                currentNote.Tasks.Add(newTask);
            }
            OnTaskChanged(currentNote.Id);

            taskTextBox.Text = string.Empty;
            PopulateCurrentTasks();
            PopulateRightCurrentTasks();
        }

        private void DeleteTaskButton_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click += DeleteTaskButton_Click;
            }
        }

        private void DeleteTaskButton_Unloaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click -= DeleteTaskButton_Click;
            }
        }

        private void DeleteTaskButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is TaskItemViewModel vm)
            {
                NoteData? note = null;
                lock (MemoStorage.Notes)
                {
                    note = MemoStorage.Notes.Find(n => n.Id == vm.ParentNoteId);
                }
                if (note != null)
                {
                    lock (note.Tasks)
                    {
                        note.Tasks.Remove(vm);
                    }
                    OnTaskChanged(vm.ParentNoteId);
                    PopulateCurrentTasks();
                    PopulateRightCurrentTasks();
                }
            }
        }

        private void ClearCompletedTasks_Click(object sender, RoutedEventArgs e)
        {
            var currentNote = MemoStorage.CurrentNote;
            if (currentNote == null) return;

            MemoStorage.LoadTasksForNoteSync(currentNote);
            bool removedAny = false;
            lock (currentNote.Tasks)
            {
                for (int i = currentNote.Tasks.Count - 1; i >= 0; i--)
                {
                    if (currentNote.Tasks[i].IsCompleted)
                    {
                        currentNote.Tasks.RemoveAt(i);
                        removedAny = true;
                    }
                }
            }

            if (removedAny)
            {
                OnTaskChanged(currentNote.Id);
                PopulateCurrentTasks();
                PopulateRightCurrentTasks();
            }
        }

        private void TaskItemGrid_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (sender is Grid grid)
            {
                var justDoItBtn = grid.FindName("JustDoItTaskButton") as FrameworkElement;
                if (justDoItBtn != null)
                {
                    justDoItBtn.Visibility = Visibility.Visible;
                }
            }
        }

        private void TaskItemGrid_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
        }

        private void CurrentTaskTitleTextBlock_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            if (sender is TextBlock textBlock)
            {
                textBlock.Visibility = Visibility.Collapsed;
                var parentGrid = textBlock.Parent as Grid;
                if (parentGrid != null)
                {
                    var textBox = parentGrid.FindName("CurrentTaskTitleTextBox") as TextBox;
                    if (textBox != null)
                    {
                        textBox.Visibility = Visibility.Visible;
                        textBox.Focus(FocusState.Programmatic);
                        textBox.SelectAll();
                    }
                }
            }
        }

        private void CurrentTaskTitleTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox textBox)
            {
                textBox.Visibility = Visibility.Collapsed;
                var parentGrid = textBox.Parent as Grid;
                if (parentGrid != null)
                {
                    var textBlock = parentGrid.FindName("CurrentTaskTitleTextBlock") as TextBlock;
                    if (textBlock != null)
                    {
                        textBlock.Visibility = Visibility.Visible;
                    }
                }
            }
        }

        private void CurrentTaskTitleTextBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                if (sender is TextBox textBox)
                {
                    textBox.Visibility = Visibility.Collapsed;
                    var parentGrid = textBox.Parent as Grid;
                    if (parentGrid != null)
                    {
                        var textBlock = parentGrid.FindName("CurrentTaskTitleTextBlock") as TextBlock;
                        if (textBlock != null)
                        {
                            textBlock.Visibility = Visibility.Visible;
                        }
                    }
                    e.Handled = true;
                }
            }
            else if (e.Key == Windows.System.VirtualKey.Escape)
            {
                if (sender is TextBox textBox && textBox.DataContext is TaskItemViewModel vm)
                {
                    textBox.Text = vm.Title;
                    textBox.Visibility = Visibility.Collapsed;
                    var parentGrid = textBox.Parent as Grid;
                    if (parentGrid != null)
                    {
                        var textBlock = parentGrid.FindName("CurrentTaskTitleTextBlock") as TextBlock;
                        if (textBlock != null)
                        {
                            textBlock.Visibility = Visibility.Visible;
                        }
                    }
                    e.Handled = true;
                }
            }
        }

        private void RightCurrentTaskTitleTextBlock_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            if (sender is TextBlock textBlock)
            {
                textBlock.Visibility = Visibility.Collapsed;
                var parentGrid = textBlock.Parent as Grid;
                if (parentGrid != null)
                {
                    var textBox = parentGrid.FindName("RightCurrentTaskTitleTextBox") as TextBox;
                    if (textBox != null)
                    {
                        textBox.Visibility = Visibility.Visible;
                        textBox.Focus(FocusState.Programmatic);
                        textBox.SelectAll();
                    }
                }
            }
        }

        private void RightCurrentTaskTitleTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox textBox)
            {
                textBox.Visibility = Visibility.Collapsed;
                var parentGrid = textBox.Parent as Grid;
                if (parentGrid != null)
                {
                    var textBlock = parentGrid.FindName("RightCurrentTaskTitleTextBlock") as TextBlock;
                    if (textBlock != null)
                    {
                        textBlock.Visibility = Visibility.Visible;
                    }
                }
            }
        }

        private void RightCurrentTaskTitleTextBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                if (sender is TextBox textBox)
                {
                    textBox.Visibility = Visibility.Collapsed;
                    var parentGrid = textBox.Parent as Grid;
                    if (parentGrid != null)
                    {
                        var textBlock = parentGrid.FindName("RightCurrentTaskTitleTextBlock") as TextBlock;
                        if (textBlock != null)
                        {
                            textBlock.Visibility = Visibility.Visible;
                        }
                    }
                    e.Handled = true;
                }
            }
            else if (e.Key == Windows.System.VirtualKey.Escape)
            {
                if (sender is TextBox textBox && textBox.DataContext is TaskItemViewModel vm)
                {
                    textBox.Text = vm.Title;
                    textBox.Visibility = Visibility.Collapsed;
                    var parentGrid = textBox.Parent as Grid;
                    if (parentGrid != null)
                    {
                        var textBlock = parentGrid.FindName("RightCurrentTaskTitleTextBlock") as TextBlock;
                        if (textBlock != null)
                        {
                            textBlock.Visibility = Visibility.Visible;
                        }
                    }
                    e.Handled = true;
                }
            }
        }

        private void AllTaskItemGrid_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (sender is Grid grid)
            {
                var justDoItBtn = grid.FindName("AllJustDoItButton") as FrameworkElement;
                if (justDoItBtn != null)
                {
                    justDoItBtn.Visibility = Visibility.Visible;
                }
            }
        }

        private void AllTaskItemGrid_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
        }

        private void JustDoItTaskItemGrid_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (sender is Grid grid)
            {
                var justDoItBtn = grid.FindName("JustDoItToggleBtn") as FrameworkElement;
                if (justDoItBtn != null)
                {
                    justDoItBtn.Visibility = Visibility.Visible;
                }
            }
        }

        private void JustDoItTaskItemGrid_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
        }

        private void JustDoItTaskButton_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click += JustDoItButton_Click;
            }
        }

        private void JustDoItTaskButton_Unloaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click -= JustDoItButton_Click;
            }
        }

        private void AllJustDoItButton_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click += JustDoItButton_Click;
            }
        }

        private void AllJustDoItButton_Unloaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click -= JustDoItButton_Click;
            }
        }

        private void JustDoItToggleBtn_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click += JustDoItButton_Click;
            }
        }

        private void JustDoItToggleBtn_Unloaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click -= JustDoItButton_Click;
            }
        }

        private bool IsInRightSidebar(DependencyObject? obj)
        {
            while (obj != null)
            {
                if (obj == RightSidebarSplitView)
                    return true;
                if (obj == SidebarSplitView)
                    return false;
                obj = VisualTreeHelper.GetParent(obj);
            }
            return false;
        }

        private void JustDoItButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is TaskItemViewModel vm)
            {
                vm.IsJustDoIt = !vm.IsJustDoIt;
                
                // Save task changes
                OnTaskChanged(vm.ParentNoteId);
                
                // Immediately refresh views
                PopulateCurrentTasks();
                PopulateRightCurrentTasks();
                PopulateAllTasks();
                PopulateRightAllTasks();
                PopulateJustDoItTasks();
            }
        }

        private void AllTasksGroupHeader_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is AllTasksGroupViewModel group)
            {
                SwitchToNote(group.NoteId);
                if (IsInRightSidebar(btn))
                {
                    SetRightSidebarView(SidebarView.Tasks);
                }
                else
                {
                    SetSidebarView(SidebarView.Tasks);
                }
            }
        }

        private void AllTaskItem_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            var originalSource = e.OriginalSource as DependencyObject;
            var parent = originalSource;
            while (parent != null)
            {
                if (parent is CheckBox)
                {
                    return; // CheckBoxクリック時はジャンプしない
                }
                parent = VisualTreeHelper.GetParent(parent);
            }

            if (sender is Grid grid && grid.DataContext is TaskItemViewModel vm)
            {
                SwitchToNote(vm.ParentNoteId);
                if (IsInRightSidebar(grid))
                {
                    SetRightSidebarView(SidebarView.Tasks);
                }
                else
                {
                    SetSidebarView(SidebarView.Tasks);
                }
                e.Handled = true;
            }
        }

        private bool AreAllTasksGroupsEqual(List<AllTasksGroupViewModel>? listA, List<AllTasksGroupViewModel> listB)
        {
            if (listA == null) return false;
            if (listA.Count != listB.Count) return false;
            for (int i = 0; i < listB.Count; i++)
            {
                var groupA = listA[i];
                var groupB = listB[i];
                if (groupA.NoteId != groupB.NoteId || groupA.NoteTitle != groupB.NoteTitle) return false;
                if (groupA.Tasks.Count != groupB.Tasks.Count) return false;
                for (int j = 0; j < groupB.Tasks.Count; j++)
                {
                    var taskA = groupA.Tasks[j];
                    var taskB = groupB.Tasks[j];
                    if (taskA.Id != taskB.Id ||
                        taskA.Title != taskB.Title ||
                        taskA.IsCompleted != taskB.IsCompleted ||
                        taskA.IsJustDoIt != taskB.IsJustDoIt)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private static readonly Brush JustDoItActiveBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 193, 7));
        private static readonly Brush JustDoItInactiveBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 136, 136, 136));
        private static readonly Brush JustDoItTransparentBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        public static Brush GetJustDoItBrush(bool isJustDoIt)
        {
            return isJustDoIt ? JustDoItActiveBrush : JustDoItInactiveBrush;
        }

        public static Brush GetJustDoItFillBrush(bool isJustDoIt)
        {
            return isJustDoIt ? JustDoItActiveBrush : JustDoItTransparentBrush;
        }

        public static Brush GetJustDoItStrokeBrush(bool isJustDoIt)
        {
            return isJustDoIt ? JustDoItActiveBrush : JustDoItInactiveBrush;
        }

        public static Visibility BoolToVisibility(bool visible)
        {
            return visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
