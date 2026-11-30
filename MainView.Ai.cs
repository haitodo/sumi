using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sumi.Services;

namespace sumi
{
    public sealed partial class MainView : UserControl, IDisposable
    {
        private const int MaxAiInputCharacters = 20000;
        private bool _isRewriteWholeDocument = false;

        private static string? GetAiConfigurationError()
        {
            var provider = MemoStorage.ActiveAiProvider;
            if (string.IsNullOrWhiteSpace(MemoStorage.AiApiKey))
            {
                return $"【設定エラー】設定画面の「AI」で {provider} のAPIキーを入力してください。";
            }
            if (string.IsNullOrWhiteSpace(MemoStorage.AiModelName))
            {
                return $"【設定エラー】設定画面の「AI」で {provider} のモデルを選択してください。";
            }
            return null;
        }

        private static string FormatAiApiError(AiApiException error)
        {
            return error.StatusCode is { } statusCode
                ? $"【APIエラー (ステータス: {statusCode})】\n{error.ErrorDetail}"
                : $"【APIエラー】\n{error.ErrorDetail}";
        }

        private string GetEditorPlainText()
        {
            if (MemoTextBox == null) return string.Empty;
            MemoTextBox.Document.GetText(Microsoft.UI.Text.TextGetOptions.UseLf, out string plainText);
            if (plainText.EndsWith("\r") || plainText.EndsWith("\n"))
            {
                plainText = plainText.Substring(0, plainText.Length - 1);
            }
            return plainText;
        }

        private static void CopyTextToClipboard(string text)
        {
            var dataPackage = new Windows.ApplicationModel.DataTransfer.DataPackage();
            dataPackage.SetText(text ?? string.Empty);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dataPackage);
        }

        private void InsertAiResultIntoEditor(string newText, bool replaceSelection, bool replaceWholeDocument)
        {
            if (MemoTextBox == null) return;
            var doc = MemoTextBox.Document;
            var selection = doc.Selection;

            if (replaceWholeDocument)
            {
                int endPos = GetCaretEndPosition();
                if (replaceSelection)
                {
                    var wholeRange = doc.GetRange(0, endPos);
                    wholeRange.SetText(Microsoft.UI.Text.TextSetOptions.None, newText);
                    ApplyEditorThemeToRange(0, wholeRange.EndPosition);
                }
                else
                {
                    string toInsert = endPos > 0 ? "\n" + newText : newText;
                    var insertRange = doc.GetRange(endPos, endPos);
                    insertRange.SetText(Microsoft.UI.Text.TextSetOptions.None, toInsert);
                    ApplyEditorThemeToRange(endPos, insertRange.EndPosition);
                }
            }
            else
            {
                if (replaceSelection)
                {
                    int start = Math.Min(selection.StartPosition, selection.EndPosition);
                    selection.SetText(Microsoft.UI.Text.TextSetOptions.None, newText);
                    ApplyEditorThemeToRange(start, selection.EndPosition);
                }
                else
                {
                    int insertPos = Math.Max(selection.StartPosition, selection.EndPosition);
                    bool hasSelection = selection.StartPosition != selection.EndPosition;
                    string toInsert = hasSelection ? "\n" + newText : newText;
                    var insertRange = doc.GetRange(insertPos, insertPos);
                    insertRange.SetText(Microsoft.UI.Text.TextSetOptions.None, toInsert);
                    ApplyEditorThemeToRange(insertPos, insertRange.EndPosition);
                    selection.SetRange(insertRange.EndPosition, insertRange.EndPosition);
                }
            }

            MarkAsDirty();
        }

        private void AiRewriteMenuFlyout_Opened(object sender, object e)
        {
            if (AiRewriteMenuFlyout == null) return;
            AiRewriteMenuFlyout.Items.Clear();

            string selectedText = MemoTextBox.Document.Selection.Text;
            bool hasSelection = !string.IsNullOrEmpty(selectedText);

            if (!hasSelection)
            {
                string fullText = GetEditorPlainText();
                if (string.IsNullOrWhiteSpace(fullText))
                {
                    var warningItem = new MenuFlyoutItem
                    {
                        Text = "テキストを選択または入力してください",
                        IsEnabled = false
                    };
                    AiRewriteMenuFlyout.Items.Add(warningItem);
                    return;
                }

                AiRewriteMenuFlyout.Items.Add(new MenuFlyoutItem
                {
                    Text = "対象: メモ全体",
                    IsEnabled = false
                });
                AiRewriteMenuFlyout.Items.Add(new MenuFlyoutSeparator());
            }

            foreach (var item in MemoStorage.AiPrompts)
            {
                var menuItem = new MenuFlyoutItem
                {
                    Text = item.Name
                };
                menuItem.Click += (s, ev) =>
                {
                    StartAiRewrite(item.Prompt, item.Name);
                };
                AiRewriteMenuFlyout.Items.Add(menuItem);
            }
        }

        private void StartAiRewrite(string promptText, string promptName)
        {
            FindName(nameof(AiRewriteDialogOverlay));

            string selectedText = MemoTextBox.Document.Selection.Text;
            bool hasSelection = !string.IsNullOrEmpty(selectedText);
            string targetText = hasSelection ? selectedText : GetEditorPlainText();
            _isRewriteWholeDocument = !hasSelection;

            if (string.IsNullOrWhiteSpace(targetText))
            {
                return;
            }

            if (targetText.Length > MaxAiInputCharacters)
            {
                AiRewriteDialogStatusText.Text = "入力が長すぎます";
                AiRewriteResultTextBox.Text = $"AIに送信できるテキストは {MaxAiInputCharacters:N0} 文字までです。範囲を短くして再試行してください。";
                AiRewriteDialogOverlay.Visibility = Visibility.Visible;
                AiRewriteStopButton.Visibility = Visibility.Collapsed;
                AiRewriteReplaceButton.IsEnabled = false;
                AiRewriteAppendButton.IsEnabled = false;
                AiRewriteCopyButton.IsEnabled = false;
                AiRewriteAdjustButton.IsEnabled = false;
                AiRewriteRegenButton.IsEnabled = false;
                return;
            }

            _lastSelectedTextForRewrite = targetText;
            _lastSelectedPromptForRewrite = promptText;
            _lastRewritePromptName = promptName;

            _aiRewriteChatHistory.Clear();
            if (!string.IsNullOrEmpty(MemoStorage.AiSystemPrompt))
            {
                _aiRewriteChatHistory.Add(new AiMessage { Role = "system", Content = MemoStorage.AiSystemPrompt });
            }
            _aiRewriteChatHistory.Add(new AiMessage { Role = "user", Content = $"{promptText}\n\n対象テキスト:\n{targetText}" });

            AiRewriteDialogStatusText.Text = $"「{promptName}」で実行中...";
            AiRewriteResultTextBox.Text = "AIが思考しています...";
            AiRewriteDialogOverlay.Visibility = Visibility.Visible;
            AiRewriteStopButton.Visibility = Visibility.Visible;
            AiRewriteAdjustPanel.Visibility = Visibility.Collapsed;
            AiRewriteAdjustInput.Text = string.Empty;

            ExecuteAiCompletionsRequest();
        }

        private async void ExecuteAiCompletionsRequest()
        {
            _aiRewriteCts?.Cancel();

            AiRewriteReplaceButton.IsEnabled = false;
            AiRewriteAppendButton.IsEnabled = false;
            AiRewriteCopyButton.IsEnabled = false;
            AiRewriteAdjustButton.IsEnabled = false;
            AiRewriteRegenButton.IsEnabled = false;

            if (GetAiConfigurationError() is string configurationError)
            {
                AiRewriteDialogStatusText.Text = "エラー";
                AiRewriteResultTextBox.Text = configurationError;
                AiRewriteStopButton.Visibility = Visibility.Collapsed;
                return;
            }

            _aiRewriteCts = new CancellationTokenSource();
            var token = _aiRewriteCts.Token;
            AiRewriteStopButton.Visibility = Visibility.Visible;

            try
            {
                bool isFirstChunk = true;
                await AiService.StreamTextAsync(
                    MemoStorage.ActiveAiProvider,
                    MemoStorage.AiApiKey,
                    MemoStorage.AiModelName,
                    _aiRewriteChatHistory,
                    MemoStorage.AiTemperature,
                    MemoStorage.AiMaxTokens,
                    content =>
                    {
                        this.DispatcherQueue.TryEnqueue(() =>
                        {
                            if (isFirstChunk)
                            {
                                AiRewriteResultTextBox.Text = string.Empty;
                                isFirstChunk = false;
                            }
                            AiRewriteResultTextBox.Text += content;
                        });
                    },
                    token);

                this.DispatcherQueue.TryEnqueue(() =>
                {
                    AiRewriteStopButton.Visibility = Visibility.Collapsed;
                    AiRewriteReplaceButton.IsEnabled = true;
                    AiRewriteAppendButton.IsEnabled = true;
                    AiRewriteCopyButton.IsEnabled = true;
                    AiRewriteAdjustButton.IsEnabled = true;
                    AiRewriteRegenButton.IsEnabled = true;
                    AiRewriteDialogStatusText.Text = "生成完了";

                    _aiRewriteChatHistory.Add(new AiMessage { Role = "assistant", Content = AiRewriteResultTextBox.Text });
                });
            }
            catch (AiApiException ex)
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    AiRewriteResultTextBox.Text = FormatAiApiError(ex);
                    AiRewriteStopButton.Visibility = Visibility.Collapsed;
                    AiRewriteReplaceButton.IsEnabled = false;
                    AiRewriteAppendButton.IsEnabled = false;
                    AiRewriteCopyButton.IsEnabled = false;
                    AiRewriteAdjustButton.IsEnabled = true;
                    AiRewriteRegenButton.IsEnabled = true;
                    AiRewriteDialogStatusText.Text = "エラー発生";
                });
            }
            catch (OperationCanceledException)
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    AiRewriteStopButton.Visibility = Visibility.Collapsed;
                    AiRewriteReplaceButton.IsEnabled = true;
                    AiRewriteAppendButton.IsEnabled = true;
                    AiRewriteCopyButton.IsEnabled = true;
                    AiRewriteAdjustButton.IsEnabled = true;
                    AiRewriteRegenButton.IsEnabled = true;
                    AiRewriteDialogStatusText.Text = "生成を停止しました";

                    _aiRewriteChatHistory.Add(new AiMessage { Role = "assistant", Content = AiRewriteResultTextBox.Text });
                });
            }
            catch (Exception ex)
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    AiRewriteResultTextBox.Text = $"【接続エラー】\n{ex.Message}";
                    AiRewriteStopButton.Visibility = Visibility.Collapsed;
                    AiRewriteReplaceButton.IsEnabled = false;
                    AiRewriteAppendButton.IsEnabled = false;
                    AiRewriteCopyButton.IsEnabled = false;
                    AiRewriteAdjustButton.IsEnabled = true;
                    AiRewriteRegenButton.IsEnabled = true;
                    AiRewriteDialogStatusText.Text = "エラー発生";
                });
            }
        }

        private void AiRewriteDialogClose_Click(object sender, RoutedEventArgs e)
        {
            _aiRewriteCts?.Cancel();
            AiRewriteDialogOverlay.Visibility = Visibility.Collapsed;
        }

        private void AiRewriteReplace_Click(object sender, RoutedEventArgs e)
        {
            _aiRewriteCts?.Cancel();
            InsertAiResultIntoEditor(AiRewriteResultTextBox.Text, replaceSelection: true, replaceWholeDocument: _isRewriteWholeDocument);
            AiRewriteDialogOverlay.Visibility = Visibility.Collapsed;
        }

        private void AiRewriteAppend_Click(object sender, RoutedEventArgs e)
        {
            _aiRewriteCts?.Cancel();
            InsertAiResultIntoEditor(AiRewriteResultTextBox.Text, replaceSelection: false, replaceWholeDocument: _isRewriteWholeDocument);
            AiRewriteDialogOverlay.Visibility = Visibility.Collapsed;
        }

        private void AiRewriteCopy_Click(object sender, RoutedEventArgs e)
        {
            CopyTextToClipboard(AiRewriteResultTextBox.Text);
            AiRewriteDialogStatusText.Text = "コピーしました";
        }

        private void AiRewriteAdjust_Click(object sender, RoutedEventArgs e)
        {
            if (AiRewriteAdjustPanel.Visibility == Visibility.Visible)
            {
                AiRewriteAdjustPanel.Visibility = Visibility.Collapsed;
            }
            else
            {
                AiRewriteAdjustPanel.Visibility = Visibility.Visible;
                AiRewriteAdjustInput.Focus(FocusState.Programmatic);
            }
        }

        private void AiRewriteAdjustSubmit_Click(object sender, RoutedEventArgs e)
        {
            string instruction = AiRewriteAdjustInput.Text.Trim();
            if (string.IsNullOrEmpty(instruction)) return;

            if (_aiRewriteChatHistory.Count > 0 && _aiRewriteChatHistory[^1].Role != "assistant")
            {
                _aiRewriteChatHistory.Add(new AiMessage { Role = "assistant", Content = AiRewriteResultTextBox.Text });
            }

            _aiRewriteChatHistory.Add(new AiMessage { Role = "user", Content = instruction });
            AiRewriteAdjustInput.Text = string.Empty;
            AiRewriteAdjustPanel.Visibility = Visibility.Collapsed;

            AiRewriteDialogStatusText.Text = "指示を適用して再生成中...";
            AiRewriteResultTextBox.Text = "AIが思考しています...";
            
            ExecuteAiCompletionsRequest();
        }

        private void AiRewriteAdjustInput_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                AiRewriteAdjustSubmit_Click(sender, new RoutedEventArgs());
            }
        }

        private void AiRewriteRegen_Click(object sender, RoutedEventArgs e)
        {
            _aiRewriteChatHistory.Clear();
            if (!string.IsNullOrEmpty(MemoStorage.AiSystemPrompt))
            {
                _aiRewriteChatHistory.Add(new AiMessage { Role = "system", Content = MemoStorage.AiSystemPrompt });
            }
            _aiRewriteChatHistory.Add(new AiMessage { Role = "user", Content = $"{_lastSelectedPromptForRewrite}\n\n対象テキスト:\n{_lastSelectedTextForRewrite}" });

            AiRewriteDialogStatusText.Text = $"「{_lastRewritePromptName}」で再生成中...";
            AiRewriteResultTextBox.Text = "AIが思考しています...";
            AiRewriteAdjustPanel.Visibility = Visibility.Collapsed;

            ExecuteAiCompletionsRequest();
        }

        private void AiRewriteStop_Click(object sender, RoutedEventArgs e)
        {
            _aiRewriteCts?.Cancel();
        }

        #region AIで実行

        private void AiRunButton_Click(object sender, RoutedEventArgs e)
        {
            FindName(nameof(AiRunDialogOverlay));

            string selectedText = MemoTextBox.Document.Selection.Text;
            bool hasSelection = !string.IsNullOrEmpty(selectedText);

            _lastSelectedTextForRun = selectedText;

            AiRunDialogStatusText.Text = "待機中";
            if (hasSelection)
            {
                AiRunResultTextBox.Text = "選択されたテキスト：\n" + (selectedText.Length > 100 ? selectedText.Substring(0, 100) + "..." : selectedText);
                AiRunReplaceIcon.Text = "\uE105"; // 置換アイコン
                AiRunReplaceText.Text = "置換";
            }
            else
            {
                AiRunResultTextBox.Text = "テキストが選択されていません。指示文を入力すると、生成された返答をカーソル位置に挿入します。";
                AiRunReplaceIcon.Text = "\uE109"; // 挿入（追加）アイコン
                AiRunReplaceText.Text = "挿入";
            }
            
            AiRunPromptInputTextBox.Text = string.Empty;
            AiRunPromptInputTextBox.IsEnabled = true;
            AiRunExecuteButton.IsEnabled = true;
            AiRunReplaceButton.IsEnabled = false;
            AiRunAppendButton.IsEnabled = false;
            AiRunCopyButton.IsEnabled = false;
            AiRunStopButton.Visibility = Visibility.Collapsed;
            AiRunDialogOverlay.Visibility = Visibility.Visible;

            AiRunPromptInputTextBox.Focus(FocusState.Programmatic);
        }

        private void AiRunExecuteButton_Click(object sender, RoutedEventArgs e)
        {
            string promptText = AiRunPromptInputTextBox.Text.Trim();
            if (string.IsNullOrEmpty(promptText)) return;

            if (_lastSelectedTextForRun.Length > MaxAiInputCharacters)
            {
                AiRunDialogStatusText.Text = "入力が長すぎます";
                AiRunResultTextBox.Text = $"AIに送信できる選択範囲は {MaxAiInputCharacters:N0} 文字までです。範囲を短くして再試行してください。";
                AiRunReplaceButton.IsEnabled = false;
                AiRunAppendButton.IsEnabled = false;
                AiRunCopyButton.IsEnabled = false;
                return;
            }

            if (GetAiConfigurationError() is string configurationError)
            {
                AiRunDialogStatusText.Text = "エラー";
                AiRunResultTextBox.Text = configurationError;
                AiRunReplaceButton.IsEnabled = false;
                AiRunAppendButton.IsEnabled = false;
                AiRunCopyButton.IsEnabled = false;
                return;
            }

            _aiRunChatHistory.Clear();
            if (!string.IsNullOrEmpty(MemoStorage.AiSystemPrompt))
            {
                _aiRunChatHistory.Add(new AiMessage { Role = "system", Content = MemoStorage.AiSystemPrompt });
            }

            if (string.IsNullOrEmpty(_lastSelectedTextForRun))
            {
                _aiRunChatHistory.Add(new AiMessage { Role = "user", Content = promptText });
            }
            else
            {
                _aiRunChatHistory.Add(new AiMessage { Role = "user", Content = $"{promptText}\n\n対象テキスト:\n{_lastSelectedTextForRun}" });
            }

            AiRunDialogStatusText.Text = "実行中...";
            AiRunResultTextBox.Text = "AIが思考しています...";
            AiRunReplaceButton.IsEnabled = false;
            AiRunAppendButton.IsEnabled = false;
            AiRunCopyButton.IsEnabled = false;
            AiRunStopButton.Visibility = Visibility.Visible;

            ExecuteAiRunRequest();
        }

        private void AiRunPromptInputTextBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter && !Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            {
                e.Handled = true;
                AiRunExecuteButton_Click(sender, new RoutedEventArgs());
            }
        }

        private async void ExecuteAiRunRequest()
        {
            _aiRunCts?.Cancel();
            _aiRunCts = new CancellationTokenSource();
            var token = _aiRunCts.Token;

            try
            {
                bool isFirstChunk = true;
                await AiService.StreamTextAsync(
                    MemoStorage.ActiveAiProvider,
                    MemoStorage.AiApiKey,
                    MemoStorage.AiModelName,
                    _aiRunChatHistory,
                    MemoStorage.AiTemperature,
                    MemoStorage.AiMaxTokens,
                    content =>
                    {
                        this.DispatcherQueue.TryEnqueue(() =>
                        {
                            if (isFirstChunk)
                            {
                                AiRunResultTextBox.Text = string.Empty;
                                isFirstChunk = false;
                            }
                            AiRunResultTextBox.Text += content;
                        });
                    },
                    token);

                this.DispatcherQueue.TryEnqueue(() =>
                {
                    AiRunStopButton.Visibility = Visibility.Collapsed;
                    AiRunReplaceButton.IsEnabled = true;
                    AiRunAppendButton.IsEnabled = true;
                    AiRunCopyButton.IsEnabled = true;
                    AiRunDialogStatusText.Text = "生成完了";
                });
            }
            catch (AiApiException ex)
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    AiRunResultTextBox.Text = FormatAiApiError(ex);
                    AiRunStopButton.Visibility = Visibility.Collapsed;
                    AiRunReplaceButton.IsEnabled = false;
                    AiRunAppendButton.IsEnabled = false;
                    AiRunCopyButton.IsEnabled = false;
                    AiRunDialogStatusText.Text = "エラー発生";
                });
            }
            catch (OperationCanceledException)
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    AiRunStopButton.Visibility = Visibility.Collapsed;
                    AiRunReplaceButton.IsEnabled = true;
                    AiRunAppendButton.IsEnabled = true;
                    AiRunCopyButton.IsEnabled = true;
                    AiRunDialogStatusText.Text = "生成を停止しました";
                });
            }
            catch (Exception ex)
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    AiRunResultTextBox.Text = $"【接続エラー】\n{ex.Message}";
                    AiRunStopButton.Visibility = Visibility.Collapsed;
                    AiRunReplaceButton.IsEnabled = false;
                    AiRunAppendButton.IsEnabled = false;
                    AiRunCopyButton.IsEnabled = false;
                    AiRunDialogStatusText.Text = "エラー発生";
                });
            }
        }

        private void AiRunDialogClose_Click(object sender, RoutedEventArgs e)
        {
            _aiRunCts?.Cancel();
            AiRunDialogOverlay.Visibility = Visibility.Collapsed;
        }

        private void AiRunStop_Click(object sender, RoutedEventArgs e)
        {
            _aiRunCts?.Cancel();
        }

        private void AiRunReplace_Click(object sender, RoutedEventArgs e)
        {
            _aiRunCts?.Cancel();
            InsertAiResultIntoEditor(AiRunResultTextBox.Text, replaceSelection: true, replaceWholeDocument: false);
            AiRunDialogOverlay.Visibility = Visibility.Collapsed;
        }

        private void AiRunAppend_Click(object sender, RoutedEventArgs e)
        {
            _aiRunCts?.Cancel();
            InsertAiResultIntoEditor(AiRunResultTextBox.Text, replaceSelection: false, replaceWholeDocument: false);
            AiRunDialogOverlay.Visibility = Visibility.Collapsed;
        }

        private void AiRunCopy_Click(object sender, RoutedEventArgs e)
        {
            CopyTextToClipboard(AiRunResultTextBox.Text);
            AiRunDialogStatusText.Text = "コピーしました";
        }

        #endregion

        #region AIタスク生成

        private void AiTaskGenButton_Click(object sender, RoutedEventArgs e)
        {
            FindName(nameof(AiTaskGenDialogOverlay));
            AiTaskGenPreviewListView.ItemsSource = _aiTaskGenPreviewItems;

            var currentNote = MemoStorage.CurrentNote;

            if (currentNote == null)
            {
                return;
            }

            string selectedText = MemoTextBox.Document.Selection.Text;
            string targetText = !string.IsNullOrEmpty(selectedText) ? selectedText : GetEditorPlainText();

            if (string.IsNullOrWhiteSpace(targetText))
            {
                AiTaskGenDialogStatusText.Text = "テキストを選択してください";
                _aiTaskGenPreviewItems.Clear();
                _aiTaskGenPreviewItems.Add(new TaskPreviewItem { Title = "【警告】テキストを選択または入力して実行してください", IsSelected = false });
                AiTaskGenConfirmButton.IsEnabled = false;
                AiTaskGenStopButton.Visibility = Visibility.Collapsed;
                AiTaskGenDialogOverlay.Visibility = Visibility.Visible;
                return;
            }

            if (targetText.Length > MaxAiInputCharacters)
            {
                AiTaskGenDialogStatusText.Text = "入力が長すぎます";
                _aiTaskGenPreviewItems.Clear();
                _aiTaskGenPreviewItems.Add(new TaskPreviewItem
                {
                    Title = $"対象テキストは {MaxAiInputCharacters:N0} 文字以内にしてください。",
                    IsSelected = false
                });
                AiTaskGenConfirmButton.IsEnabled = false;
                AiTaskGenStopButton.Visibility = Visibility.Collapsed;
                AiTaskGenDialogOverlay.Visibility = Visibility.Visible;
                return;
            }

            _lastSelectedTextForTaskGen = targetText;
            _aiTaskGenPreviewItems.Clear();
            AiTaskGenDialogStatusText.Text = string.IsNullOrEmpty(selectedText) ? "メモ全体からタスクを考案中..." : "タスクを考案中...";
            AiTaskGenConfirmButton.IsEnabled = false;
            AiTaskGenStopButton.Visibility = Visibility.Visible;
            AiTaskGenDialogOverlay.Visibility = Visibility.Visible;

            StartAiTaskGen();
        }

        private void StartAiTaskGen()
        {
            if (GetAiConfigurationError() is string configurationError)
            {
                AiTaskGenDialogStatusText.Text = "エラー";
                _aiTaskGenPreviewItems.Clear();
                _aiTaskGenPreviewItems.Add(new TaskPreviewItem { Title = configurationError, IsSelected = false });
                AiTaskGenStopButton.Visibility = Visibility.Collapsed;
                AiTaskGenConfirmButton.IsEnabled = false;
                return;
            }

            ExecuteAiTaskGenRequest();
        }

        private async void ExecuteAiTaskGenRequest()
        {
            _aiTaskGenCts?.Cancel();
            _aiTaskGenCts = new CancellationTokenSource();
            var token = _aiTaskGenCts.Token;

            var chatHistory = new List<AiMessage>();
            if (!string.IsNullOrEmpty(MemoStorage.AiSystemPrompt))
            {
                chatHistory.Add(new AiMessage { Role = "system", Content = MemoStorage.AiSystemPrompt });
            }
            chatHistory.Add(new AiMessage
            {
                Role = "user",
                Content = $"以下のテキストを分析し、メモの内容を進めるうえで最適なタスクに分割してください。\nタスク名のみを1行1タスクの形式で出力してください。番号や記号は不要です。\n\n対象テキスト:\n{_lastSelectedTextForTaskGen}"
            });

            try
            {
                var accumulatedContent = new StringBuilder();
                await AiService.StreamTextAsync(
                    MemoStorage.ActiveAiProvider,
                    MemoStorage.AiApiKey,
                    MemoStorage.AiModelName,
                    chatHistory,
                    MemoStorage.AiTemperature,
                    MemoStorage.AiMaxTokens,
                    content => accumulatedContent.Append(content),
                    token);

                this.DispatcherQueue.TryEnqueue(() =>
                {
                    ParseAndPopulateTaskGenPreview(accumulatedContent.ToString());
                    AiTaskGenStopButton.Visibility = Visibility.Collapsed;
                    AiTaskGenConfirmButton.IsEnabled = _aiTaskGenPreviewItems.Count > 0 && _aiTaskGenPreviewItems.Any(i => i.IsSelected && !string.IsNullOrWhiteSpace(i.Title));
                    AiTaskGenDialogStatusText.Text = "生成完了（登録するタスクを確認・編集してください）";
                });
            }
            catch (AiApiException ex)
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    AiTaskGenDialogStatusText.Text = "APIエラー";
                    _aiTaskGenPreviewItems.Clear();
                    _aiTaskGenPreviewItems.Add(new TaskPreviewItem { Title = $"【APIエラー】 {ex.ErrorDetail}", IsSelected = false });
                    AiTaskGenStopButton.Visibility = Visibility.Collapsed;
                });
            }
            catch (OperationCanceledException)
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    AiTaskGenStopButton.Visibility = Visibility.Collapsed;
                    AiTaskGenDialogStatusText.Text = "生成を停止しました";
                });
            }
            catch (Exception ex)
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    AiTaskGenDialogStatusText.Text = "エラー発生";
                    _aiTaskGenPreviewItems.Clear();
                    _aiTaskGenPreviewItems.Add(new TaskPreviewItem { Title = $"【エラー】 {ex.Message}", IsSelected = false });
                    AiTaskGenStopButton.Visibility = Visibility.Collapsed;
                });
            }
        }

        private void ParseAndPopulateTaskGenPreview(string text)
        {
            _aiTaskGenPreviewItems.Clear();
            string[] lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line)) continue;

                // リストプレフィックス（"- ", "* ", "1. ", "・ " など）の除去
                if (line.StartsWith("- [ ]") || line.StartsWith("- [x]") || line.StartsWith("- [ ]") || line.StartsWith("- [X]"))
                {
                    line = line.Substring(5).Trim();
                }
                
                while (line.Length > 0 && (line[0] == '-' || line[0] == '*' || line[0] == '・' || line[0] == '+' || line[0] == '◦' || line[0] == '▪'))
                {
                    line = line.Substring(1).Trim();
                }

                int digitCount = 0;
                while (digitCount < line.Length && char.IsDigit(line[digitCount]))
                {
                    digitCount++;
                }
                if (digitCount > 0 && digitCount < line.Length && (line[digitCount] == '.' || line[digitCount] == ')' || line[digitCount] == '-'))
                {
                    line = line.Substring(digitCount + 1).Trim();
                }

                if (!string.IsNullOrEmpty(line))
                {
                    var item = new TaskPreviewItem { Title = line, IsSelected = true };
                    item.PropertyChanged += PreviewItem_PropertyChanged;
                    _aiTaskGenPreviewItems.Add(item);
                }
            }
        }

        private void PreviewItem_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(TaskPreviewItem.IsSelected) || e.PropertyName == nameof(TaskPreviewItem.Title))
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    AiTaskGenConfirmButton.IsEnabled = _aiTaskGenPreviewItems.Count > 0 && _aiTaskGenPreviewItems.Any(i => i.IsSelected && !string.IsNullOrWhiteSpace(i.Title));
                });
            }
        }

        private void AiTaskGenConfirm_Click(object sender, RoutedEventArgs e)
        {
            _aiTaskGenCts?.Cancel();

            var currentNote = MemoStorage.CurrentNote;

            if (currentNote != null)
            {
                MemoStorage.LoadTasksForNoteSync(currentNote);
                
                bool anyAdded = false;
                foreach (var previewItem in _aiTaskGenPreviewItems)
                {
                    if (previewItem.IsSelected && !string.IsNullOrWhiteSpace(previewItem.Title))
                    {
                        var newTask = new TaskItemViewModel(
                            Guid.NewGuid().ToString(),
                            currentNote.Id,
                            previewItem.Title.Trim(),
                            false,
                            DateTime.UtcNow,
                            () => OnTaskChanged(currentNote.Id)
                        );
                        lock (currentNote.Tasks)
                        {
                            currentNote.Tasks.Add(newTask);
                        }
                        anyAdded = true;
                    }
                }

                if (anyAdded)
                {
                    OnTaskChanged(currentNote.Id);
                    PopulateCurrentTasks();
                    PopulateRightCurrentTasks();
                }
            }

            AiTaskGenDialogOverlay.Visibility = Visibility.Collapsed;
        }

        private void AiTaskGenDialogClose_Click(object sender, RoutedEventArgs e)
        {
            _aiTaskGenCts?.Cancel();
            AiTaskGenDialogOverlay.Visibility = Visibility.Collapsed;
        }

        private void AiTaskGenStop_Click(object sender, RoutedEventArgs e)
        {
            _aiTaskGenCts?.Cancel();
        }

        #endregion
    }
}
