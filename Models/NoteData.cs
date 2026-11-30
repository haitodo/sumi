using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace sumi
{
    /// <summary>
    /// メモのデータモデルです。
    /// </summary>
    public class NoteData
    {
        private string _id = string.Empty;

        public string Id
        {
            get => _id;
            set
            {
                _id = value ?? string.Empty;
                NumericId = long.TryParse(_id, out long num) ? num : 0;
            }
        }

        /// <summary>
        /// ソート時の文字列パースコストを回避するためのキャッシュ済み数値ID
        /// </summary>
        public long NumericId { get; private set; }

        public bool IsPinned { get; set; }
        public DateTime LastOpened { get; set; }
        public string Content { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public int CharCount { get; set; }
        public int UncompletedTaskCount { get; set; }
        public int JustDoItTaskCount { get; set; }
        private ObservableCollection<TaskItemViewModel>? _tasks;
        public ObservableCollection<TaskItemViewModel> Tasks => _tasks ??= new();
        public bool HasLoadedTasks { get; set; }
        public List<string> Tags { get; set; } = new();
    }
}
