namespace Mixcut.Core.Enums;

/// <summary>复用强度</summary>
public enum ReuseLevel
{
    /// <summary>不复用</summary>
    None,
    /// <summary>轻度复用（系数 1.5）</summary>
    Light,
    /// <summary>中度复用（系数 2.0）</summary>
    Medium,
    /// <summary>高度复用（系数 3.0）</summary>
    Heavy
}
