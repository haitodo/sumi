using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace sumi
{
    public sealed partial class MainWindow : Window, IDisposable
    {
        private void PreloadNoteContentForSearch()
        {
            List<NoteData> notes;
            string currentNoteId = MemoStorage.CurrentNoteId;
            lock (MemoStorage.Notes)
            {
                notes = new List<NoteData>(MemoStorage.Notes);
            }

            foreach (var note in notes)
            {
                // The editor owns the current note's live cache while it is open.
                if (note.Id != currentNoteId)
                {
                    MemoStorage.EnsureNoteLoaded(note);
                }
            }

            this.DispatcherQueue.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                RefreshAllNotesLists);
        }

        private void HighlightTimer_Tick(object? sender, object e)
        {
            _highlightTimer.Stop();
            _highlightedNoteId = null;
            RefreshAllNotesLists();
        }

        private void NoteItemButton_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click += NoteItem_Click;
            }
        }

        private void NoteItemButton_Unloaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click -= NoteItem_Click;
            }
        }

        private void PinItemButton_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click += PinItem_Click;
            }
        }

        private void PinItemButton_Unloaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click -= PinItem_Click;
            }
        }

        private void DeleteItemButton_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click += DeleteItem_Click;
            }
        }

        private void DeleteItemButton_Unloaded(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                btn.Click -= DeleteItem_Click;
            }
        }

        private void NoteSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _noteSearchTimer.Stop();
            _noteSearchTimer.Start();
        }
        private void NoteSearchTimer_Tick(DispatcherQueueTimer sender, object args)
        {
            _noteSearchTimer.Stop();
            PopulateNotesList(NoteSearchBox?.Text ?? string.Empty);
        }

        private void NoteSearchBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                _noteSearchTimer.Stop();
                PopulateNotesList(NoteSearchBox.Text);
                var pinnedVMs = PinnedListView.ItemsSource as List<NoteItemViewModel>;
                if (pinnedVMs != null && pinnedVMs.Count > 0)
                {
                    OnNoteSelected(pinnedVMs[0].Id);
                    e.Handled = true;
                    return;
                }

                var normalVMs = NotesListView.ItemsSource as List<NoteItemViewModel>;
                if (normalVMs != null && normalVMs.Count > 0)
                {
                    OnNoteSelected(normalVMs[0].Id);
                    e.Handled = true;
                    return;
                }
            }
        }

        private void SidebarNoteSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _sidebarNoteSearchTimer.Stop();
            _sidebarNoteSearchTimer.Start();
        }

        private void SidebarNoteSearchTimer_Tick(DispatcherQueueTimer sender, object args)
        {
            _sidebarNoteSearchTimer.Stop();
            PopulateSidebarNotesList(SidebarNoteSearchBox?.Text ?? string.Empty);
        }

        private void SidebarNoteSearchBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                _sidebarNoteSearchTimer.Stop();
                PopulateSidebarNotesList(SidebarNoteSearchBox.Text);
                var pinnedVMs = SidebarPinnedListView.ItemsSource as List<NoteItemViewModel>;
                if (pinnedVMs != null && pinnedVMs.Count > 0)
                {
                    OnNoteSelected(pinnedVMs[0].Id);
                    e.Handled = true;
                    return;
                }

                var normalVMs = SidebarNotesListView.ItemsSource as List<NoteItemViewModel>;
                if (normalVMs != null && normalVMs.Count > 0)
                {
                    OnNoteSelected(normalVMs[0].Id);
                    e.Handled = true;
                    return;
                }
            }
        }

        private void NotesFlyout_Opened(object? sender, object? e)
        {
            if (NoteSearchBox != null) NoteSearchBox.Text = string.Empty;
            PopulateNotesList();
            NoteSearchBox?.Focus(FocusState.Programmatic);
        }

        private void NotesFlyout_Closed(object? sender, object? e)
        {
        }

        private void NoteItemGrid_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (sender is Grid grid)
            {
                // アクションボタンを表示
                var actionsPanel = grid.FindName("ActionsPanel") as UIElement;
                if (actionsPanel != null) actionsPanel.Visibility = Visibility.Visible;

                // ホバー専用レイヤーを表示
                var hoverOverlay = grid.FindName("HoverOverlay") as UIElement;
                if (hoverOverlay != null) hoverOverlay.Visibility = Visibility.Visible;
            }
        }

        private void NoteItemGrid_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (sender is Grid grid)
            {
                // アクションボタンを非表示
                var actionsPanel = grid.FindName("ActionsPanel") as UIElement;
                // Actions remain visible so keyboard and touch users can discover them.
                if (actionsPanel != null) actionsPanel.Visibility = Visibility.Visible;

                // ホバー専用レイヤーを非表示
                var hoverOverlay = grid.FindName("HoverOverlay") as UIElement;
                if (hoverOverlay != null) hoverOverlay.Visibility = Visibility.Collapsed;
            }
        }

        private void OnNoteSelected(string id)
        {
            string searchQuery = string.Empty;
            if (NotesFlyout != null && NotesFlyout.IsOpen)
            {
                searchQuery = NoteSearchBox?.Text?.Trim() ?? string.Empty;
            }
            else if (SidebarSplitView != null && SidebarSplitView.IsPaneOpen && _currentSidebarView == SidebarView.Notes)
            {
                searchQuery = SidebarNoteSearchBox?.Text?.Trim() ?? string.Empty;
            }
            else if (RightSidebarSplitView != null && RightSidebarSplitView.IsPaneOpen && _currentRightSidebarView == SidebarView.Notes)
            {
                searchQuery = RightSidebarNoteSearchBox?.Text?.Trim() ?? string.Empty;
            }

            SwitchToNote(id);
            if (NotesFlyout != null && NotesFlyout.IsOpen)
            {
                NotesFlyout.Hide();
            }
            else if (SidebarSplitView != null && SidebarSplitView.IsPaneOpen && !MemoStorage.IsSidebarPinned)
            {
                SidebarSplitView.IsPaneOpen = false;
            }

            if (!string.IsNullOrEmpty(searchQuery))
            {
                this.DispatcherQueue.TryEnqueue(
                    DispatcherQueuePriority.Low,
                    () =>
                    {
                        if (MemoStorage.CurrentNoteId != id || MemoTextBox == null) return;
                        var doc = MemoTextBox.Document;
                        int docLen = doc.GetRange(0, int.MaxValue).Length;
                        var range = doc.GetRange(0, docLen);
                        if (range.FindText(searchQuery, docLen, Microsoft.UI.Text.FindOptions.None) > 0)
                        {
                            doc.Selection.SetRange(range.StartPosition, range.EndPosition);
                            doc.Selection.ScrollIntoView(Microsoft.UI.Text.PointOptions.None);
                            MemoTextBox.Focus(FocusState.Programmatic);
                        }
                    });
            }
        }

        private void NoteItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.DataContext is NoteItemViewModel vm)
            {
                OnNoteSelected(vm.Id);
            }
        }

        private void PinItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.DataContext is NoteItemViewModel vm)
            {
                NoteData? note = null;
                lock (MemoStorage.Notes)
                {
                    note = MemoStorage.Notes.Find(n => n.Id == vm.Id);
                }
                if (note != null)
                {
                    lock (MemoStorage.Notes)
                    {
                        note.IsPinned = !note.IsPinned;
                    }
                    QueueSaveSettings();

                    // ハイライトの開始
                    _highlightedNoteId = note.Id;
                    _highlightTimer.Stop(); // 既に動いている場合は一旦停止
                    _highlightTimer.Start();

                    RefreshAllNotesLists();
                }
            }
        }

        private void DeleteItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.DataContext is NoteItemViewModel vm)
            {
                if (vm.Id == MemoStorage.CurrentNoteId)
                {
                    DeleteCurrentNote();
                }
                else
                {
                    MemoStorage.DeleteNote(vm.Id);
                }
                RefreshAllNotesLists();
            }
        }

        private void SwitchToNote(string id, bool updateLastOpened = true)
        {
            if (id == MemoStorage.CurrentNoteId) return;

            if (_isDirty)
            {
                MemoTextBox.Document.GetText(Microsoft.UI.Text.TextGetOptions.UseLf, out string plainText);
                MemoTextBox.Document.GetText(Microsoft.UI.Text.TextGetOptions.FormatRtf, out string rtfText);
                if (plainText.EndsWith("\r") || plainText.EndsWith("\n")) 
                    plainText = plainText.Substring(0, plainText.Length - 1);

                rtfText = TrimTrailingRtfPar(rtfText);

                if (MemoStorage.SaveNoteTextSync(MemoStorage.CurrentNoteId, plainText, rtfText))
                {
                    _isDirty = false;
                }
                else
                {
                    ShowSaveFailure("メモを保存できませんでした。編集内容を保持しています。");
                    return;
                }
            }

            MemoStorage.SetCurrentNote(id, updateLastOpened, persistMetadata: false);
            QueueSaveSettings();

            NoteData? note = null;
            lock (MemoStorage.Notes)
            {
                note = MemoStorage.Notes.Find(n => n.Id == id);
            }

            if (note != null)
            {
                MemoTextBox.TextChanged -= MemoTextBox_TextChanged;
                _isRestoring = true;

                string rtfData = MemoStorage.LoadNoteRtf(id);
                try
                {
                    if (rtfData.StartsWith("{\\rtf1"))
                    {
                        MemoTextBox.Document.SetText(Microsoft.UI.Text.TextSetOptions.FormatRtf, rtfData);
                        // 既存の文字装飾を保護しながら、末尾の段落記号や新規入力箇所の基準サイズを設定値に合わせる
                        ApplyGlobalThemeToEditor(preserveFormatting: true);
                    }
                    else
                    {
                        MemoTextBox.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, rtfData);
                        // プレーンテキストの場合は、現在のデフォルトテーマ（フォントファミリー、サイズ、行間等）を適用する。
                        ApplyGlobalThemeToEditor(preserveFormatting: false, isPlainText: true);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[RTF Load Fallback Error] {ex.Message}");
                    MemoTextBox.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, rtfData);
                    ApplyGlobalThemeToEditor(preserveFormatting: false, isPlainText: true);
                }

                TitleTextBlock.Text = note.Title;
                UpdateCharCount(note.CharCount);
                UpdateHeaderTags();

                if (PlaceholderTextBlock != null)
                {
                    MemoTextBox.Document.GetText(Microsoft.UI.Text.TextGetOptions.UseLf, out string plainText);
                    if (plainText.EndsWith("\r") || plainText.EndsWith("\n"))
                        plainText = plainText.Substring(0, plainText.Length - 1);
                    PlaceholderTextBlock.Visibility = string.IsNullOrEmpty(plainText) ? Visibility.Visible : Visibility.Collapsed;
                }

                if (SidebarSplitView != null && SidebarSplitView.IsPaneOpen)
                {
                    if (_currentSidebarView == SidebarView.Tasks)
                    {
                        PopulateCurrentTasks();
                    }
                    else if (_currentSidebarView == SidebarView.Notes)
                    {
                        PopulateSidebarNotesList(SidebarNoteSearchBox.Text);
                    }
                }
                if (RightSidebarSplitView != null && RightSidebarSplitView.IsPaneOpen)
                {
                    if (_currentRightSidebarView == SidebarView.Tasks)
                    {
                        PopulateRightCurrentTasks();
                    }
                    else if (_currentRightSidebarView == SidebarView.Notes)
                    {
                        PopulateRightSidebarNotesList(RightSidebarNoteSearchBox.Text);
                    }
                }

                this.DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    () =>
                    {
                        MemoTextBox.TextChanged -= MemoTextBox_TextChanged;
                        MemoTextBox.TextChanged += MemoTextBox_TextChanged;
                        _isRestoring = false;
                        UpdateFormatButtonStates();
                    });
            }
        }

        /// <summary>
        /// Ctrl+[ で一つ前のメモに移動します（先頭の場合は移動しない）。
        /// </summary>
        private void NavigateToPreviousNote()
        {
            var ordered = GetOrderedNoteIds();
            int idx = ordered.IndexOf(MemoStorage.CurrentNoteId);
            if (idx > 0)
            {
                // ナビゲーションでは LastOpened を更新しない（順序が変わるとループするため）
                SwitchToNote(ordered[idx - 1], updateLastOpened: false);
            }
        }

        /// <summary>
        /// Ctrl+] で一つ次のメモに移動します（末尾の場合は移動しない）。
        /// </summary>
        private void NavigateToNextNote()
        {
            var ordered = GetOrderedNoteIds();
            int idx = ordered.IndexOf(MemoStorage.CurrentNoteId);
            if (idx >= 0 && idx < ordered.Count - 1)
            {
                // ナビゲーションでは LastOpened を更新しない（順序が変わるとループするため）
                SwitchToNote(ordered[idx + 1], updateLastOpened: false);
            }
        }

        /// <summary>
        /// ピン留め優先、LastOpened降順でソートしたメモIDリストを返します。
        /// </summary>
        private List<string> GetOrderedNoteIds()
        {
            List<NoteData> notes;
            bool isSidebarNotesActive = SidebarSplitView != null && SidebarSplitView.IsPaneOpen && _currentSidebarView == SidebarView.Notes;
            string activeQuery = isSidebarNotesActive ? (SidebarNoteSearchBox?.Text ?? string.Empty) : string.Empty;
            if (isSidebarNotesActive && (!string.IsNullOrWhiteSpace(activeQuery) || !string.IsNullOrEmpty(_activeLeftTagFilter)))
            {
                notes = GetFilteredNotes(activeQuery, _activeLeftTagFilter);
            }
            else
            {
                lock (MemoStorage.Notes)
                {
                    notes = new List<NoteData>(MemoStorage.Notes);
                }
            }
            // ピン留め→通常の順、各グループ内は作成日時（Id）数値降順
            notes.Sort((a, b) =>
            {
                if (a.IsPinned != b.IsPinned) return a.IsPinned ? -1 : 1;
                return CompareNotesByIdDescending(a, b);
            });
            return notes.ConvertAll(n => n.Id);
        }

        private List<NoteData> GetFilteredNotes(string filter, string tagFilter = "")
        {
            string query = filter.Trim();
            List<NoteData> notes;
            lock (MemoStorage.Notes)
            {
                notes = new List<NoteData>(MemoStorage.Notes);
            }

            var filteredNotes = new List<NoteData>(notes.Count);
            foreach (var note in notes)
            {
                if (string.IsNullOrEmpty(query))
                {
                    if (!string.IsNullOrEmpty(tagFilter))
                    {
                        if (tagFilter == "Untagged" && note.Tags.Count > 0) continue;
                        if (tagFilter != "Untagged" && !note.Tags.Contains(tagFilter, StringComparer.OrdinalIgnoreCase)) continue;
                    }
                    filteredNotes.Add(note);
                    continue;
                }
                // ファイル I/O は Notes のロック外で行い、検索中に保存処理を止めない。
                MemoStorage.EnsureNoteLoaded(note);
                if (!note.Title.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !note.Content.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(tagFilter))
                {
                    if (tagFilter == "Untagged" && note.Tags.Count > 0) continue;
                    if (tagFilter != "Untagged" && !note.Tags.Contains(tagFilter, StringComparer.OrdinalIgnoreCase)) continue;
                }

                filteredNotes.Add(note);
            }

            return filteredNotes;
        }

        private NoteItemViewModel CreateNoteItemViewModel(NoteData note)
        {
            bool isCurrent = note.Id == MemoStorage.CurrentNoteId;
            string subtitle = isCurrent
                ? $"編集中 • {note.CharCount} 文字"
                : $"{GetRelativeTimeText(note.LastOpened)} • {note.CharCount} 文字";
            if (note.UncompletedTaskCount > 0)
            {
                subtitle += $" • タスク {note.UncompletedTaskCount}";
            }
            bool isHighlighted = note.Id == _highlightedNoteId;

            return new NoteItemViewModel(note.Id, note.Title, subtitle, note.IsPinned, isCurrent, isHighlighted);
        }

        private void PopulateNoteListSections(
            string filter,
            string tagFilter,
            ItemsControl? recentListView,
            ItemsControl? pinnedListView,
            ItemsControl? notesListView,
            FrameworkElement? recentSection,
            FrameworkElement? pinnedSection,
            FrameworkElement? notesSection)
        {
            var query = filter.Trim();
            var pinnedVMs = new List<NoteItemViewModel>();
            var normalVMs = new List<NoteItemViewModel>();
            var recentVMs = new List<NoteItemViewModel>();

            List<NoteData> filteredNotes = GetFilteredNotes(query, tagFilter);

            // Pinned/Notes 用に作成日時（Id）の数値降順でソート（順番が変わらないようにするため）
            filteredNotes.Sort(CompareNotesByIdDescending);

            foreach (var note in filteredNotes)
            {
                var vm = CreateNoteItemViewModel(note);

                if (note.IsPinned) pinnedVMs.Add(vm);
                else normalVMs.Add(vm);
            }

            // Recent 用に LastOpened 降順でソート
            if (MemoStorage.RecentNotesCount > 0)
            {
                var recentNotes = new List<NoteData>(filteredNotes);
                recentNotes.Sort((a, b) => b.LastOpened.CompareTo(a.LastOpened));
                foreach (var note in recentNotes.Take(MemoStorage.RecentNotesCount))
                {
                    var vm = CreateNoteItemViewModel(note);
                    recentVMs.Add(vm);
                }
            }

            UpdateNoteListItemsSource(recentListView, recentVMs);
            UpdateNoteListItemsSource(pinnedListView, pinnedVMs);
            UpdateNoteListItemsSource(notesListView, normalVMs);

            if (recentSection != null) recentSection.Visibility = (recentVMs.Count > 0 && MemoStorage.RecentNotesCount > 0) ? Visibility.Visible : Visibility.Collapsed;
            if (pinnedSection != null) pinnedSection.Visibility = pinnedVMs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (notesSection != null) notesSection.Visibility = normalVMs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void PopulateNotesList(string filter = "")
        {
            PopulateNoteListSections(
                filter,
                "",
                RecentListView,
                PinnedListView,
                NotesListView,
                RecentSection,
                PinnedSection,
                NotesSection);
        }

        private void PopulateSidebarNotesList(string filter = "")
        {
            PopulateNoteListSections(
                filter,
                _activeLeftTagFilter,
                SidebarRecentListView,
                SidebarPinnedListView,
                SidebarNotesListView,
                SidebarRecentSection,
                SidebarPinnedSection,
                SidebarNotesSection);
        }

        private void PopulateRightSidebarNotesList(string filter = "")
        {
            PopulateNoteListSections(
                filter,
                _activeRightTagFilter,
                RightSidebarRecentListView,
                RightSidebarPinnedListView,
                RightSidebarNotesListView,
                RightSidebarRecentSection,
                RightSidebarPinnedSection,
                RightSidebarNotesSection);
        }

        public void RefreshAllNotesLists()
        {
            // 表示されているビューのみ更新し、非表示のリストに対する無駄な全件走査・要素生成を抑制
            if (NotesFlyout != null && NotesFlyout.IsOpen)
            {
                PopulateNotesList(NoteSearchBox?.Text ?? "");
            }
            if (_currentSidebarView == SidebarView.Notes && (SidebarSplitView?.IsPaneOpen == true || MemoStorage.IsSidebarPinned))
            {
                PopulateSidebarNotesList(SidebarNoteSearchBox?.Text ?? "");
            }
            if (_currentRightSidebarView == SidebarView.Notes && (RightSidebarSplitView?.IsPaneOpen == true || MemoStorage.IsRightSidebarPinned))
            {
                PopulateRightSidebarNotesList(RightSidebarNoteSearchBox?.Text ?? "");
            }
        }

        private void RightSidebarNoteSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _rightSidebarNoteSearchTimer.Stop();
            _rightSidebarNoteSearchTimer.Start();
        }

        private void RightSidebarNoteSearchTimer_Tick(DispatcherQueueTimer sender, object args)
        {
            _rightSidebarNoteSearchTimer.Stop();
            PopulateRightSidebarNotesList(RightSidebarNoteSearchBox?.Text ?? string.Empty);
        }

        private void RightSidebarNoteSearchBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                _rightSidebarNoteSearchTimer.Stop();
                PopulateRightSidebarNotesList(RightSidebarNoteSearchBox.Text);
                var pinnedVMs = RightSidebarPinnedListView.ItemsSource as List<NoteItemViewModel>;
                if (pinnedVMs != null && pinnedVMs.Count > 0)
                {
                    OnNoteSelected(pinnedVMs[0].Id);
                    e.Handled = true;
                    return;
                }

                var normalVMs = RightSidebarNotesListView.ItemsSource as List<NoteItemViewModel>;
                if (normalVMs != null && normalVMs.Count > 0)
                {
                    OnNoteSelected(normalVMs[0].Id);
                    e.Handled = true;
                    return;
                }
            }
        }

        private string GetRelativeTimeText(DateTime lastOpened)
        {
            var localTime = lastOpened.ToLocalTime();
            var now = DateTime.Now;
            var span = now - localTime;

            if (span.TotalSeconds < 0) return "たった今";
            if (span.TotalSeconds < 60) return "たった今";
            if (span.TotalMinutes < 60)
            {
                int mins = (int)span.TotalMinutes;
                return $"{mins}分前";
            }
            if (span.TotalHours < 24 && localTime.Date == now.Date)
            {
                int hours = (int)span.TotalHours;
                return $"{hours}時間前";
            }
            if (localTime.Date == now.Date.AddDays(-1))
            {
                return "昨日";
            }
            if (span.TotalDays < 7)
            {
                int days = (int)span.TotalDays;
                return $"{days}日前";
            }
            return $"{localTime:M月d日}";
        }

        private void UpdateNoteListItemsSource(ItemsControl? listControl, List<NoteItemViewModel> items)
        {
            if (listControl == null) return;

            var currentList = listControl.ItemsSource as IList<NoteItemViewModel>;
            if (!AreNoteListsEqual(currentList, items))
            {
                listControl.ItemsSource = null;
                listControl.ItemsSource = items;
            }
        }

        private static int CompareNotesByIdDescending(NoteData a, NoteData b)
        {
            if (a.NumericId != 0 && b.NumericId != 0)
            {
                return b.NumericId.CompareTo(a.NumericId);
            }
            return string.Compare(b.Id, a.Id, StringComparison.Ordinal);
        }

        private bool AreNoteListsEqual(IList<NoteItemViewModel>? listA, List<NoteItemViewModel> listB)
        {
            if (listA == null) return false;
            if (listA.Count != listB.Count) return false;
            for (int i = 0; i < listB.Count; i++)
            {
                var itemA = listA[i];
                var itemB = listB[i];
                if (itemA.Id != itemB.Id ||
                    itemA.Title != itemB.Title ||
                    itemA.Subtitle != itemB.Subtitle ||
                    itemA.IsPinned != itemB.IsPinned ||
                    itemA.IsCurrent != itemB.IsCurrent ||
                    itemA.IsHighlighted != itemB.IsHighlighted)
                {
                    return false;
                }
            }
            return true;
        }

        private void NewButton_Click(object sender, RoutedEventArgs e)
        {
            // 1. 現在表示中のメモが空の場合は、新しく作成せずそのままフォーカスする
            NoteData? currentNote = null;
            lock (MemoStorage.Notes)
            {
                currentNote = MemoStorage.Notes.Find(n => n.Id == MemoStorage.CurrentNoteId);
            }

            if (currentNote != null && string.IsNullOrWhiteSpace(currentNote.Content))
            {
                MemoTextBox.Focus(FocusState.Programmatic);
                return;
            }

            // 2. 既存のメモの中に中身が空のメモがある場合は、新規作成せずにそのメモを表示する
            NoteData? emptyNote = null;
            lock (MemoStorage.Notes)
            {
                // ロード完了かつ内容が空のメモを検索
                emptyNote = MemoStorage.Notes.Find(n => n.Id != MemoStorage.CurrentNoteId && n.Title != "Loading..." && string.IsNullOrWhiteSpace(n.Content));
            }

            if (emptyNote != null)
            {
                SwitchToNote(emptyNote.Id, updateLastOpened: true);
                _highlightedNoteId = emptyNote.Id;
                _highlightTimer.Stop();
                _highlightTimer.Start();
                RefreshAllNotesLists();
                MemoTextBox.Focus(FocusState.Programmatic);
                return;
            }

            // 3. 空のメモが存在しない場合のみ新規作成する
            if (_isDirty)
            {
                MemoTextBox.Document.GetText(Microsoft.UI.Text.TextGetOptions.UseLf, out string plainText);
                MemoTextBox.Document.GetText(Microsoft.UI.Text.TextGetOptions.FormatRtf, out string rtfText);
                if (plainText.EndsWith("\r") || plainText.EndsWith("\n")) 
                    plainText = plainText.Substring(0, plainText.Length - 1);

                rtfText = TrimTrailingRtfPar(rtfText);

                if (MemoStorage.SaveNoteTextSync(MemoStorage.CurrentNoteId, plainText, rtfText))
                {
                    _isDirty = false;
                }
                else
                {
                    ShowSaveFailure("メモを保存できませんでした。編集内容を保持しています。");
                    return;
                }
            }

            var newNote = MemoStorage.CreateNewNote();
            
            MemoTextBox.TextChanged -= MemoTextBox_TextChanged;
            _isRestoring = true;
            MemoTextBox.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, string.Empty);
            ApplyGlobalThemeToEditor(preserveFormatting: false, isPlainText: true);

            TitleTextBlock.Text = newNote.Title;
            UpdateCharCount(0);
            UpdateHeaderTags(); // 新規メモにはタグがないためヘッダーのタグ表示をクリア

            if (PlaceholderTextBlock != null)
            {
                PlaceholderTextBlock.Visibility = Visibility.Visible;
            }

            this.DispatcherQueue.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () =>
                {
                    MemoTextBox.TextChanged -= MemoTextBox_TextChanged;
                    MemoTextBox.TextChanged += MemoTextBox_TextChanged;
                    _isRestoring = false;
                    UpdateFormatButtonStates();
                    MemoTextBox.Focus(FocusState.Programmatic);
                });
        }

        public void DeleteCurrentNote()
        {
            string currentId = MemoStorage.CurrentNoteId;
            if (string.IsNullOrEmpty(currentId)) return;

            string nextId = string.Empty;
            List<NoteData> sorted;
            lock (MemoStorage.Notes)
            {
                sorted = new List<NoteData>(MemoStorage.Notes);
            }
            sorted.Sort((a, b) => b.LastOpened.CompareTo(a.LastOpened));
            foreach (var note in sorted)
            {
                if (note.Id != currentId)
                {
                    nextId = note.Id;
                    break;
                }
            }

            MemoStorage.DeleteNote(currentId);
            _isDirty = false;

            if (!string.IsNullOrEmpty(nextId))
            {
                SwitchToNote(nextId);
            }
            else
            {
                var newNote = MemoStorage.CreateNewNote();
                
                MemoTextBox.TextChanged -= MemoTextBox_TextChanged;
                MemoTextBox.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, string.Empty);
                ApplyGlobalThemeToEditor();
                TitleTextBlock.Text = newNote.Title;
                UpdateCharCount(0);
                UpdateHeaderTags(); // 新規メモにはタグがないためヘッダーのタグ表示をクリア

                this.DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    () =>
                    {
                        MemoTextBox.TextChanged -= MemoTextBox_TextChanged;
                        MemoTextBox.TextChanged += MemoTextBox_TextChanged;
                        UpdateFormatButtonStates();
                    });
            }

            MemoTextBox.Focus(FocusState.Programmatic);
        }

        private void DeleteConfirmButton_Click(object sender, RoutedEventArgs e)
        {
            DeleteConfirmFlyout.Hide();
            DeleteCurrentNote();
        }

        private void DeleteCancelButton_Click(object sender, RoutedEventArgs e)
        {
            DeleteConfirmFlyout.Hide();
        }

        private void DeleteConfirmFlyout_Opened(object sender, object e)
        {
            DeleteCancelButton.Focus(FocusState.Programmatic);
        }

        private void MemoTextBox_TextChanged(object sender, RoutedEventArgs e)
        {
            if (_isRestoring) return;

            // 入力時はプレーンテキストのみを取得し、文字数とタイトルUIだけ更新する
            MemoTextBox.Document.GetText(Microsoft.UI.Text.TextGetOptions.UseLf, out string plainText);
            if (plainText.EndsWith("\r") || plainText.EndsWith("\n")) 
                plainText = plainText.Substring(0, plainText.Length - 1);

            NoteData? currentNote = null;
            lock (MemoStorage.Notes) { currentNote = MemoStorage.Notes.Find(n => n.Id == MemoStorage.CurrentNoteId); }

            // ロード直後の遅延イベント等による不要な _isDirty 化を防ぐため、
            // テキストに変化がない場合は早期リターンする。
            // (ただし、すでに _isDirty が true の場合は装飾変更等の可能性があるためスルーする)
            if (currentNote != null && currentNote.Content == plainText && !_isDirty)
            {
                return;
            }

            if (PlaceholderTextBlock != null)
            {
                PlaceholderTextBlock.Visibility = string.IsNullOrEmpty(plainText) ? Visibility.Visible : Visibility.Collapsed;
            }

            _isDirty = true;
            _revision++;
            _scheduler.Schedule(); // RTF生成と保存はスケジューラーに任せる

            if (currentNote != null)
            {
                lock (MemoStorage.Notes)
                {
                    currentNote.Content = plainText; // 検索用にキャッシュ
                    currentNote.Title = MemoStorage.GetTitleFromContent(plainText);
                    currentNote.CharCount = plainText.Length;
                }
                TitleTextBlock.Text = currentNote.Title; 
            }
            UpdateCharCount(plainText.Length);

            if (FindReplacePanel != null && FindReplacePanel.Visibility == Visibility.Visible)
            {
                _findRecalcTimer.Stop();
                _findRecalcTimer.Start();
            }
        }

        private int _currentNoteCharCount = 0;

        private void UpdateCharCount(int length)
        {
            _currentNoteCharCount = length;
            UpdateCharCountWithSelection();
        }

        private void UpdateCharCountWithSelection()
        {
            if (CharCountTextBlock == null) return;

            int selLen = 0;
            if (MemoTextBox?.Document?.Selection != null)
            {
                var sel = MemoTextBox.Document.Selection;
                selLen = Math.Abs(sel.EndPosition - sel.StartPosition);
                if (selLen > _currentNoteCharCount)
                {
                    selLen = _currentNoteCharCount;
                }
            }

            CharCountTextBlock.Text = selLen > 0
                ? $"{selLen} / {_currentNoteCharCount} 文字"
                : $"{_currentNoteCharCount} 文字";
        }
    }
}
