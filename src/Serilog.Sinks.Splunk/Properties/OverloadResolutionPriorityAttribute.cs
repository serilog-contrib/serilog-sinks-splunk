#if !NET9_0_OR_GREATER
using System;

namespace System.Runtime.CompilerServices
{
    // Allow C# 13+ callers to resolve the same overloads on earlier target frameworks.
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    internal sealed class OverloadResolutionPriorityAttribute : Attribute
    {
        public OverloadResolutionPriorityAttribute(int priority) => Priority = priority;

        public int Priority { get; }
    }
}
#endif
