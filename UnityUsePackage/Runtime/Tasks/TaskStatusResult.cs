#nullable enable
using System;
using System.Collections.Generic;

namespace UnityUse.Runtime.Tasks
{
    [Serializable]
    public class TaskStatusResult
    {
        public bool success = true;
        public bool found;
        public TaskRecord? task;
    }

    [Serializable]
    public class TaskListResult
    {
        public bool success = true;
        public List<TaskRecord> tasks = new();
        public int count;
    }
}
