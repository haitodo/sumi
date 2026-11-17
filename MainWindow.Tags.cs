using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace sumi
{
    public sealed partial class MainWindow : Window, IDisposable
    {
        private static readonly Brush DefaultTagBackgroundBrush = new SolidColorBrush(ColorHelper.FromArgb(255, 0x33, 0x33, 0x33));
        private static readonly Brush DefaultTagForegroundBrush = new SolidColorBrush(ColorHelper.FromArgb(255, 0xcc, 0xcc, 0xcc));
        private static readonly ConcurrentDictionary<string, (Brush Background, Brush Foreground)> TagBrushesCache = new(StringComparer.OrdinalIgnoreCase);

        private static Windows.UI.Color ColorFromHsl(double h, double s, double l)
        {
            s /= 100.0;
            l /= 100.0;
            double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = l - c / 2.0;
            double r = 0, g = 0, b = 0;

            if (0 <= h && h < 60) { r = c; g = x; b = 0; }
            else if (60 <= h && h < 120) { r = x; g = c; b = 0; }
            else if (120 <= h && h < 180) { r = 0; g = c; b = x; }
            else if (180 <= h && h < 240) { r = 0; g = x; b = c; }
            else if (240 <= h && h < 300) { r = x; g = 0; b = c; }
            else if (300 <= h && h < 360) { r = c; g = 0; b = x; }

            byte red = (byte)Math.Clamp((r + m) * 255, 0, 255);
            byte green = (byte)Math.Clamp((g + m) * 255, 0, 255);
            byte blue = (byte)Math.Clamp((b + m) * 255, 0, 255);

            return ColorHelper.FromArgb(255, red, green, blue);
        }

        private static (Brush Background, Brush Foreground) GetTagBrushes(string tag)
        {
            if (string.IsNullOrEmpty(tag))
            {
                return (DefaultTagBackgroundBrush, DefaultTagForegroundBrush);
            }

            return TagBrushesCache.GetOrAdd(tag, static key =>
            {
                int hash = 0;
                foreach (char c in key)
                {
                    hash = c + (hash << 5) - hash;
                }

                double hue = Math.Abs(hash % 360);
                double saturation = 55.0; // 落ち着いた鮮やかさ
                double lightness = 28.0;   // ダークモードに合う暗めの背景色

                var bgColor = ColorFromHsl(hue, saturation, lightness);
                var fgColor = ColorFromHsl(hue, saturation, 88.0); // 視認性の高い前景色

                return (new SolidColorBrush(bgColor), new SolidColorBrush(fgColor));
            });
        }

        private void PopulateTagsView()
        {
            PopulateTagList(LeftTagsListContainer, _activeLeftTagFilter, _sidebarTagQuery, isRight: false);
        }

        private void PopulateRightTagsView()
        {
            PopulateTagList(RightTagsListContainer, _activeRightTagFilter, _rightSidebarTagQuery, isRight: true);
        }

        private void PopulateTagList(StackPanel? container, string activeTagFilter, string tagQuery, bool isRight)
        {
            if (container == null) return;
            container.Children.Clear();

            // 1. "すべてのメモ" item
            AddSidebarTagItem(container, "すべてのメモ", string.Empty, activeTagFilter == string.Empty, isRight: isRight);

            // 2. "Untagged" item and tag statistics
            var (allTags, tagCounts, untaggedCount) = MemoStorage.GetTagStatistics();
            AddSidebarTagItem(container, "タグなし", "Untagged", activeTagFilter == "Untagged", untaggedCount, isRight);

            // 3. Regular tags
            foreach (var tag in allTags)
            {
                if (!string.IsNullOrEmpty(tagQuery) && !tag.Contains(tagQuery, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int tagNoteCount = tagCounts.TryGetValue(tag, out int c) ? c : 0;
                AddSidebarTagItem(container, "# " + tag, tag, activeTagFilter == tag, tagNoteCount, isRight);
            }
        }

        private void AddSidebarTagItem(StackPanel container, string displayText, string tagValue, bool isSelected, int count = -1, bool isRight = false)
        {
            var grid = new Grid
            {
                Padding = new Thickness(12, 8, 12, 8),
                CornerRadius = new CornerRadius(4),
                Background = isSelected ? new SolidColorBrush(ColorHelper.FromArgb(32, 255, 255, 255)) : new SolidColorBrush(Colors.Transparent)
            };

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(4)
            };
            btn.Resources["ButtonBackgroundPointerOver"] = new SolidColorBrush(ColorHelper.FromArgb(20, 255, 255, 255));
            btn.Resources["ButtonBackgroundPressed"] = new SolidColorBrush(ColorHelper.FromArgb(35, 255, 255, 255));

            // TextBlock for Tag Name
            var txt = new TextBlock
            {
                Text = displayText,
                FontSize = 13,
                Foreground = new SolidColorBrush(Colors.White),
                VerticalAlignment = VerticalAlignment.Center
            };
            
            // Set Color coloring if it is a tag (starts with #)
            if (displayText.StartsWith("# ") && tagValue != "Untagged")
            {
                var (bg, fg) = GetTagBrushes(tagValue);
                txt.Foreground = fg;
            }

            Grid.SetColumn(txt, 0);
            grid.Children.Add(txt);

            // TextBlock for Note Count
            if (count >= 0)
            {
                var cntTxt = new TextBlock
                {
                    Text = count.ToString(),
                    FontSize = 11,
                    Foreground = new SolidColorBrush(ColorHelper.FromArgb(255, 153, 153, 153)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0)
                };
                Grid.SetColumn(cntTxt, 1);
                grid.Children.Add(cntTxt);
            }

            btn.Content = grid;
            btn.Click += (s, e) =>
            {
                if (isRight)
                {
                    _activeRightTagFilter = tagValue;
                    MemoStorage.LastSelectedRightTag = tagValue;
                    QueueSaveSettings();
                    SetRightSidebarActiveTagFilterUI();
                    SetRightSidebarView(SidebarView.Notes);
                }
                else
                {
                    _activeLeftTagFilter = tagValue;
                    MemoStorage.LastSelectedTag = tagValue;
                    QueueSaveSettings();
                    SetSidebarActiveTagFilterUI();
                    SetSidebarView(SidebarView.Notes);
                }
            };

            container.Children.Add(btn);
        }

        private void SetSidebarActiveTagFilterUI()
        {
            UpdateActiveTagFilterUI(
                SidebarActiveTagFilterGrid,
                SidebarActiveTagFilterTextBlock,
                _activeLeftTagFilter,
                SidebarNoteSearchBox?.Text ?? string.Empty,
                PopulateSidebarNotesList);
        }

        private void SetRightSidebarActiveTagFilterUI()
        {
            UpdateActiveTagFilterUI(
                RightSidebarActiveTagFilterGrid,
                RightSidebarActiveTagFilterTextBlock,
                _activeRightTagFilter,
                RightSidebarNoteSearchBox?.Text ?? string.Empty,
                PopulateRightSidebarNotesList);
        }

        private void UpdateActiveTagFilterUI(
            Grid? filterGrid,
            TextBlock? filterTextBlock,
            string activeTagFilter,
            string searchText,
            Action<string> populateNotesList)
        {
            if (filterGrid == null || filterTextBlock == null) return;

            if (string.IsNullOrEmpty(activeTagFilter))
            {
                filterGrid.Visibility = Visibility.Collapsed;
            }
            else
            {
                filterGrid.Visibility = Visibility.Visible;
                filterTextBlock.Text = activeTagFilter == "Untagged" ? "タグなし" : activeTagFilter;
            }

            populateNotesList(searchText);
        }

        private void ClearSidebarActiveTagFilter_Click(object sender, RoutedEventArgs e)
        {
            _activeLeftTagFilter = string.Empty;
            MemoStorage.LastSelectedTag = string.Empty;
            QueueSaveSettings();
            SetSidebarActiveTagFilterUI();
        }

        private void ClearRightSidebarActiveTagFilter_Click(object sender, RoutedEventArgs e)
        {
            _activeRightTagFilter = string.Empty;
            MemoStorage.LastSelectedRightTag = string.Empty;
            QueueSaveSettings();
            SetRightSidebarActiveTagFilterUI();
        }

        private void SidebarTagSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is TextBox tb)
            {
                _sidebarTagQuery = tb.Text.Trim();
                PopulateTagsView();
            }
        }

        private void RightSidebarTagSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is TextBox tb)
            {
                _rightSidebarTagQuery = tb.Text.Trim();
                PopulateRightTagsView();
            }
        }

        private void UpdateHeaderTags()
        {
            if (HeaderTagsPanel == null) return;
            HeaderTagsPanel.Children.Clear();

            NoteData? currentNote = null;
            lock (MemoStorage.Notes)
            {
                currentNote = MemoStorage.Notes.Find(n => n.Id == MemoStorage.CurrentNoteId);
            }

            if (currentNote != null)
            {
                foreach (var tag in currentNote.Tags)
                {
                    var (bg, fg) = GetTagBrushes(tag);
                    var btn = new Button
                    {
                        Content = tag,
                        FontSize = 10.5,
                        Foreground = fg,
                        Background = bg,
                        BorderThickness = new Thickness(0),
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(8, 2, 8, 2),
                        MinHeight = 0,
                        MinWidth = 0,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    btn.Resources["ButtonBackgroundPointerOver"] = bg;
                    btn.Resources["ButtonBackgroundPressed"] = bg;
                    btn.Resources["ButtonForegroundPointerOver"] = fg;
                    btn.Resources["ButtonForegroundPressed"] = fg;
                    ToolTipService.SetToolTip(btn, "クリックしてこのタグで絞り込む");
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, $"タグ {tag} で絞り込む");

                    string capturedTag = tag;
                    btn.Click += (s, ev) =>
                    {
                        _activeLeftTagFilter = (_activeLeftTagFilter == capturedTag) ? string.Empty : capturedTag;
                        MemoStorage.LastSelectedTag = _activeLeftTagFilter;
                        QueueSaveSettings();
                        SetSidebarActiveTagFilterUI();
                        SetSidebarView(SidebarView.Notes);
                    };

                    HeaderTagsPanel.Children.Add(btn);
                }
            }
        }

        private void ManageTagsFlyout_Opened(object sender, object e)
        {
            if (NewTagTextBox != null)
            {
                NewTagTextBox.Text = string.Empty;
            }
            PopulateManageTagsList();
        }

        private void PopulateManageTagsList()
        {
            if (ManageTagsListContainer == null) return;
            ManageTagsListContainer.Children.Clear();

            NoteData? currentNote = null;
            lock (MemoStorage.Notes)
            {
                currentNote = MemoStorage.Notes.Find(n => n.Id == MemoStorage.CurrentNoteId);
            }

            if (currentNote == null) return;
            var allTags = MemoStorage.GetAllTags();


            foreach (var tag in allTags)
            {
                var isChecked = currentNote.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase);

                var grid = new Grid { Padding = new Thickness(4, 2, 4, 2) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var cb = new CheckBox
                {
                    Content = tag,
                    IsChecked = isChecked,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var (bg, fg) = GetTagBrushes(tag);
                cb.Foreground = fg;

                cb.Checked += (s, ev) =>
                {
                    if (!currentNote.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    {
                        currentNote.Tags.Add(tag);
                        QueueSaveSettings();
                        UpdateHeaderTags();
                        RefreshAllTagsViews();
                    }
                };

                cb.Unchecked += (s, ev) =>
                {
                    if (currentNote.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    {
                        currentNote.Tags.Remove(tag);
                        QueueSaveSettings();
                        UpdateHeaderTags();
                        RefreshAllTagsViews();
                    }
                };

                Grid.SetColumn(cb, 0);
                grid.Children.Add(cb);

                // AOT/Releaseビルドで動的リソース参照がクラッシュするのを防ぐため安全に取得
                Style? iconButtonStyle = null;
                try
                {
                    if (RootGrid != null)
                    {
                        iconButtonStyle = RootGrid.Resources["IconButtonStyle"] as Style;
                    }
                }
                catch
                {
                    // リソース取得失敗時のフォールバック処理は下部で行います
                }

                var delBtn = new Button
                {
                    Content = "\uE74D",
                    FontFamily = new FontFamily("Segoe Fluent Icons"),
                    Width = 24,
                    Height = 24,
                    FontSize = 10,
                    Foreground = new SolidColorBrush(ColorHelper.FromArgb(255, 255, 69, 58)),
                    VerticalAlignment = VerticalAlignment.Center
                };

                if (iconButtonStyle != null)
                {
                    delBtn.Style = iconButtonStyle;
                }
                else
                {
                    // スタイルが見つからない・適用できない場合は手動でスタイルを模倣
                    delBtn.Background = new SolidColorBrush(Colors.Transparent);
                    delBtn.BorderThickness = new Thickness(0);
                    delBtn.CornerRadius = new CornerRadius(4);
                    delBtn.Padding = new Thickness(0);
                }

                delBtn.Click += (s, ev) =>
                {
                    lock (MemoStorage.Notes)
                    {
                        foreach (var note in MemoStorage.Notes)
                        {
                            note.Tags.Remove(tag);
                        }
                    }
                    QueueSaveSettings();
                    UpdateHeaderTags();
                    PopulateManageTagsList();
                    RefreshAllTagsViews();
                };

                Grid.SetColumn(delBtn, 1);
                grid.Children.Add(delBtn);

                ManageTagsListContainer.Children.Add(grid);
            }
        }

        private void RefreshAllTagsViews()
        {
            PopulateTagsView();
            PopulateRightTagsView();
            PopulateSidebarNotesList(SidebarNoteSearchBox != null ? SidebarNoteSearchBox.Text : "");
            PopulateRightSidebarNotesList(RightSidebarNoteSearchBox != null ? RightSidebarNoteSearchBox.Text : "");
        }

        private void AddTag_Click(object sender, RoutedEventArgs e)
        {
            AddNewTagFromTextBox();
        }

        private void NewTagTextBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                AddNewTagFromTextBox();
                e.Handled = true;
            }
        }

        private void AddNewTagFromTextBox()
        {
            if (NewTagTextBox == null) return;
            string text = NewTagTextBox.Text.Trim().Replace("|", "_").Replace(",", "_");
            if (!string.IsNullOrEmpty(text))
            {
                NoteData? currentNote = null;
                lock (MemoStorage.Notes)
                {
                    currentNote = MemoStorage.Notes.Find(n => n.Id == MemoStorage.CurrentNoteId);
                }

                if (currentNote != null)
                {
                    if (!currentNote.Tags.Contains(text, StringComparer.OrdinalIgnoreCase))
                    {
                        currentNote.Tags.Add(text);
                        QueueSaveSettings();
                        UpdateHeaderTags();
                        RefreshAllTagsViews();
                    }
                    NewTagTextBox.Text = string.Empty;
                    PopulateManageTagsList();
                }
            }
        }
    }
}
