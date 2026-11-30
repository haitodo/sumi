using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace sumi
{
    public sealed partial class MainView : UserControl, IDisposable
    {
        /// <summary>
        /// 左右のサイドバーの表示・非表示を切り替えます。
        /// </summary>
        private void ToggleSidebarsButton_Click(object sender, RoutedEventArgs e)
        {
            bool isLeftOpen = SidebarSplitView != null && SidebarSplitView.IsPaneOpen;
            bool isRightOpen = RightSidebarSplitView != null && RightSidebarSplitView.IsPaneOpen;

            if (isLeftOpen || isRightOpen)
            {
                // どちらかのサイドバーが開いている場合は、両方を非表示にする
                if (SidebarSplitView != null)
                {
                    SidebarSplitView.IsPaneOpen = false;
                }
                if (RightSidebarSplitView != null)
                {
                    RightSidebarSplitView.IsPaneOpen = false;
                }
            }
            else
            {
                // 両方閉じている場合は、両方を表示する
                if (SidebarSplitView != null && !SidebarSplitView.IsPaneOpen)
                {
                    SidebarSplitView.IsPaneOpen = true;
                }
                if (RightSidebarSplitView != null && !RightSidebarSplitView.IsPaneOpen)
                {
                    RightSidebarSplitView.IsPaneOpen = true;
                }
            }
        }

        /// <summary>
        /// 左右のサイドバーの開閉状態に応じて、トグルボタンのアイコンとツールチップを更新します。
        /// </summary>
        private void UpdateSidebarToggleButtonState()
        {
            if (ToggleSidebarsButton == null) return;

            if (_isLeftSidebarTargetOpen || _isRightSidebarTargetOpen)
            {
                // どちらかのサイドバーが開いている場合は「両方非表示」の状態にする
                ToggleSidebarsButton.Content = "\uEDB4";
                ToolTipService.SetToolTip(ToggleSidebarsButton, "両方非表示");
            }
            else
            {
                // 両方のサイドバーが閉じている場合は「両方表示」の状態にする
                ToggleSidebarsButton.Content = "\uF57C";
                ToolTipService.SetToolTip(ToggleSidebarsButton, "両方表示");
            }
        }

        private void SidebarSplitView_PaneOpening(SplitView sender, object args)
        {
            _isLeftSidebarTargetOpen = true;
            if (!_isInitializing) UpdateSidebarControls(_currentSidebarView, right: false, showContent: true);
            UpdateSidebarToggleButtonState();
        }

        private void SidebarSplitView_PaneClosing(SplitView sender, SplitViewPaneClosingEventArgs args)
        {
            _isLeftSidebarTargetOpen = false;
            UpdateSidebarToggleButtonState();
        }

        private void RightSidebarSplitView_PaneOpening(SplitView sender, object args)
        {
            _isRightSidebarTargetOpen = true;
            if (!_isInitializing) UpdateSidebarControls(_currentRightSidebarView, right: true, showContent: true);
            UpdateSidebarToggleButtonState();
        }

        private void RightSidebarSplitView_PaneClosing(SplitView sender, SplitViewPaneClosingEventArgs args)
        {
            _isRightSidebarTargetOpen = false;
            UpdateSidebarToggleButtonState();
        }

        private void HamburgerButton_Click(object sender, RoutedEventArgs e)
        {
            SidebarSplitView.IsPaneOpen = !SidebarSplitView.IsPaneOpen;
        }

        private void NotesMenuButton_Click(object sender, RoutedEventArgs e)
        {
            SetSidebarView(SidebarView.Notes);
        }

        private void NotesButton_Click(object sender, RoutedEventArgs e)
        {
            SetSidebarView(SidebarView.Notes);
        }

        private void TasksMenuButton_Click(object sender, RoutedEventArgs e)
        {
            SetSidebarView(SidebarView.Tasks);
        }

        private void AllTasksMenuButton_Click(object sender, RoutedEventArgs e)
        {
            SetSidebarView(SidebarView.AllTasks);
        }

        private void JustDoItMenuButton_Click(object sender, RoutedEventArgs e)
        {
            SetSidebarView(SidebarView.JustDoIt);
        }

        private void TagsMenuButton_Click(object sender, RoutedEventArgs e)
        {
            SetSidebarView(SidebarView.Tags);
        }

        private void RightNotesMenuButton_Click(object sender, RoutedEventArgs e)
        {
            SetRightSidebarView(SidebarView.Notes);
        }

        private void RightTasksMenuButton_Click(object sender, RoutedEventArgs e)
        {
            SetRightSidebarView(SidebarView.Tasks);
        }

        private void RightAllTasksMenuButton_Click(object sender, RoutedEventArgs e)
        {
            SetRightSidebarView(SidebarView.AllTasks);
        }

        private void RightJustDoItMenuButton_Click(object sender, RoutedEventArgs e)
        {
            SetRightSidebarView(SidebarView.JustDoIt);
        }

        private void RightTagsMenuButton_Click(object sender, RoutedEventArgs e)
        {
            SetRightSidebarView(SidebarView.Tags);
        }

        private void RightHamburgerButton_Click(object sender, RoutedEventArgs e)
        {
            RightSidebarSplitView.IsPaneOpen = !RightSidebarSplitView.IsPaneOpen;
        }

        private Grid? _leftView;
        private Grid? _rightView;

        private void SetSidebarView(SidebarView view)
        {
            _currentSidebarView = view;
            MemoStorage.LastSidebarView = view.ToString();
            QueueSaveSettings();
            if (SidebarSplitView.IsPaneOpen) UpdateSidebarControls(view, right: false, showContent: true);
            else SidebarSplitView.IsPaneOpen = true;
        }

        private void SetRightSidebarView(SidebarView view)
        {
            _currentRightSidebarView = view;
            MemoStorage.LastRightSidebarView = view.ToString();
            QueueSaveSettings();
            if (RightSidebarSplitView.IsPaneOpen) UpdateSidebarControls(view, right: true, showContent: true);
            else RightSidebarSplitView.IsPaneOpen = true;
        }

        private void UpdateSidebarControls(SidebarView view, bool right, bool showContent)
        {
            (right ? RightPaneTitleTextBlock : PaneTitleTextBlock).Text = view switch
            {
                SidebarView.AllTasks => "All Tasks",
                SidebarView.JustDoIt => "Just Do It",
                _ => view.ToString()
            };
            (right ? RightNotesActiveIndicator : NotesActiveIndicator).Visibility = VisibleWhen(view == SidebarView.Notes);
            (right ? RightTasksActiveIndicator : TasksActiveIndicator).Visibility = VisibleWhen(view == SidebarView.Tasks);
            (right ? RightAllTasksActiveIndicator : AllTasksActiveIndicator).Visibility = VisibleWhen(view == SidebarView.AllTasks);
            (right ? RightJustDoItActiveIndicator : JustDoItActiveIndicator).Visibility = VisibleWhen(view == SidebarView.JustDoIt);
            (right ? RightTagsActiveIndicator : TagsActiveIndicator).Visibility = VisibleWhen(view == SidebarView.Tags);

            var delete = right ? RightDeleteModeButton : DeleteModeButton;
            delete.Visibility = VisibleWhen(view == SidebarView.Tasks);
            (right ? RightClearCompletedTasksButton : ClearCompletedTasksButton).Visibility = delete.Visibility;
            if (view != SidebarView.Tasks) delete.IsChecked = false;
            if (!showContent) return;

            string name = view switch
            {
                SidebarView.Notes => right ? nameof(RightNotesViewContainer) : nameof(NotesViewContainer),
                SidebarView.Tasks => right ? nameof(RightTasksViewContainer) : nameof(TasksViewContainer),
                SidebarView.AllTasks => right ? nameof(RightAllTasksViewContainer) : nameof(AllTasksViewContainer),
                SidebarView.JustDoIt => right ? nameof(RightJustDoItTasksViewContainer) : nameof(JustDoItViewContainer),
                _ => right ? nameof(RightTagsViewContainer) : nameof(TagsViewContainer)
            };
            var next = (Grid)FindName(name);
            ref Grid? previous = ref (right ? ref _rightView : ref _leftView);
            if (previous != null && previous != next) previous.Visibility = Visibility.Collapsed;
            previous = next;
            next.Visibility = Visibility.Visible;
            if (right) PopulateRightSidebarView(view);
            else PopulateSidebarView(view);
        }

        private static Visibility VisibleWhen(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

        private void PopulateSidebarView(SidebarView view)
        {
            if (view == SidebarView.Notes)
            {
                if (SidebarNoteSearchBox != null) SidebarNoteSearchBox.Text = string.Empty;
                SetSidebarActiveTagFilterUI();
                PopulateSidebarNotesList();
                SidebarNoteSearchBox?.Focus(FocusState.Programmatic);
            }
            else if (view == SidebarView.Tasks)
            {
                PopulateCurrentTasks();
                AddTaskBox?.Focus(FocusState.Programmatic);
            }
            else if (view == SidebarView.AllTasks)
            {
                PopulateAllTasks();
            }
            else if (view == SidebarView.JustDoIt)
            {
                PopulateJustDoItTasks();
            }
            else if (view == SidebarView.Tags)
            {
                PopulateTagsView();
                SidebarTagSearchBox?.Focus(FocusState.Programmatic);
            }
        }

        private void PopulateRightSidebarView(SidebarView view)
        {
            if (view == SidebarView.Notes)
            {
                if (RightSidebarNoteSearchBox != null) RightSidebarNoteSearchBox.Text = string.Empty;
                SetRightSidebarActiveTagFilterUI();
                PopulateRightSidebarNotesList();
                RightSidebarNoteSearchBox?.Focus(FocusState.Programmatic);
            }
            else if (view == SidebarView.Tasks)
            {
                PopulateRightCurrentTasks();
                RightAddTaskBox?.Focus(FocusState.Programmatic);
            }
            else if (view == SidebarView.AllTasks)
            {
                PopulateRightAllTasks();
            }
            else if (view == SidebarView.JustDoIt)
            {
                PopulateJustDoItTasks();
            }
            else if (view == SidebarView.Tags)
            {
                PopulateRightTagsView();
                RightSidebarTagSearchBox?.Focus(FocusState.Programmatic);
            }
        }

        private void SidebarSplitView_PaneOpened(SplitView sender, object args)
        {
            if (MemoStorage.IsSidebarOpen) return;
            MemoStorage.IsSidebarOpen = true;
            QueueSaveSettings();

            // Focus the appropriate input control once the pane is fully opened
            if (_currentSidebarView == SidebarView.Notes)
            {
                SidebarNoteSearchBox?.Focus(FocusState.Programmatic);
            }
            else if (_currentSidebarView == SidebarView.Tasks)
            {
                AddTaskBox?.Focus(FocusState.Programmatic);
            }
        }

        private void SidebarSplitView_PaneClosed(SplitView sender, object args)
        {
            if (!MemoStorage.IsSidebarOpen) return;
            MemoStorage.IsSidebarOpen = false;
            QueueSaveSettings();
        }

        private void RightSidebarSplitView_PaneOpened(SplitView sender, object args)
        {
            if (MemoStorage.IsRightSidebarOpen) return;
            MemoStorage.IsRightSidebarOpen = true;
            QueueSaveSettings();

            // Focus the appropriate input control once the pane is fully opened
            if (_currentRightSidebarView == SidebarView.Notes)
            {
                RightSidebarNoteSearchBox?.Focus(FocusState.Programmatic);
            }
            else if (_currentRightSidebarView == SidebarView.Tasks)
            {
                RightAddTaskBox?.Focus(FocusState.Programmatic);
            }
        }

        private void RightSidebarSplitView_PaneClosed(SplitView sender, object args)
        {
            if (!MemoStorage.IsRightSidebarOpen) return;
            MemoStorage.IsRightSidebarOpen = false;
            QueueSaveSettings();
        }

        private void PinSidebarButton_Click(object sender, RoutedEventArgs e)
        {
            if (PinSidebarButton != null && SidebarSplitView != null)
            {
                bool pinned = PinSidebarButton.IsChecked ?? false;
                MemoStorage.IsSidebarPinned = pinned;
                SidebarSplitView.DisplayMode = pinned ? SplitViewDisplayMode.CompactInline : SplitViewDisplayMode.CompactOverlay;
                if (SidebarPinFilledIcon != null)
                {
                    SidebarPinFilledIcon.Visibility = pinned ? Visibility.Visible : Visibility.Collapsed;
                }
                QueueSaveSettings();
            }
        }

        private void Resizer_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (sender is FrameworkElement element && SidebarSplitView != null)
            {
                _isResizing = true;
                element.CapturePointer(e.Pointer);
                var pt = e.GetCurrentPoint(this.Content);
                _startPointerPositionX = pt.Position.X;
                _startOpenPaneLength = SidebarSplitView.OpenPaneLength;
                e.Handled = true;
            }
        }

        private void Resizer_PointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (_isResizing && SidebarSplitView != null)
            {
                var pt = e.GetCurrentPoint(this.Content);
                double deltaX = pt.Position.X - _startPointerPositionX;
                double newWidth = _startOpenPaneLength + deltaX;
                newWidth = Math.Clamp(newWidth, 200, 600);
                SidebarSplitView.OpenPaneLength = newWidth;
                e.Handled = true;
            }
        }

        private void Resizer_PointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (_isResizing && SidebarSplitView != null)
            {
                if (sender is FrameworkElement element)
                {
                    element.ReleasePointerCapture(e.Pointer);
                }
                _isResizing = false;
                MemoStorage.SidebarWidth = SidebarSplitView.OpenPaneLength;
                QueueSaveSettings();
                e.Handled = true;
            }
        }

        private void PinRightSidebarButton_Click(object sender, RoutedEventArgs e)
        {
            if (PinRightSidebarButton != null && RightSidebarSplitView != null)
            {
                bool pinned = PinRightSidebarButton.IsChecked ?? false;
                MemoStorage.IsRightSidebarPinned = pinned;
                RightSidebarSplitView.DisplayMode = pinned ? SplitViewDisplayMode.CompactInline : SplitViewDisplayMode.CompactOverlay;
                if (RightSidebarPinFilledIcon != null)
                {
                    RightSidebarPinFilledIcon.Visibility = pinned ? Visibility.Visible : Visibility.Collapsed;
                }
                QueueSaveSettings();
            }
        }

        private void RightResizer_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (sender is FrameworkElement element && RightSidebarSplitView != null)
            {
                _isRightResizing = true;
                element.CapturePointer(e.Pointer);
                var pt = e.GetCurrentPoint(this.Content);
                _startRightPointerPositionX = pt.Position.X;
                _startRightOpenPaneLength = RightSidebarSplitView.OpenPaneLength;
                e.Handled = true;
            }
        }

        private void RightResizer_PointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (_isRightResizing && RightSidebarSplitView != null)
            {
                var pt = e.GetCurrentPoint(this.Content);
                double deltaX = pt.Position.X - _startRightPointerPositionX;
                double newWidth = _startRightOpenPaneLength - deltaX;
                newWidth = Math.Clamp(newWidth, 200, 600);
                RightSidebarSplitView.OpenPaneLength = newWidth;
                e.Handled = true;
            }
        }

        private void RightResizer_PointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (_isRightResizing && RightSidebarSplitView != null)
            {
                if (sender is FrameworkElement element)
                {
                    element.ReleasePointerCapture(e.Pointer);
                }
                _isRightResizing = false;
                MemoStorage.RightSidebarWidth = RightSidebarSplitView.OpenPaneLength;
                QueueSaveSettings();
                e.Handled = true;
            }
        }
    }
}
