#nullable enable
using System;
using System.Collections.Generic;

namespace UnityUse.Runtime.Tasks
{
    [Serializable]
    internal class TaskStatusResult
    {
        public bool success = true;
        public bool found;
        public TaskRecord? task;
    }

    [Serializable]
    internal class TaskListResult
    {
        public bool success = true;
        public List<TaskRecord> tasks = new();
        public int count;
    }
}
