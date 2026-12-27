using System;

namespace Questionable.Model.Common;

[AttributeUsage(AttributeTargets.Property)]
public sealed class IgnoreWhenDefaultInstanceAttribute : Attribute;
