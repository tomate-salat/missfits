namespace Misspeak;

/// <summary>How a <see cref="DialogueCombination"/> joins what is wired into it.</summary>
public enum CombineMode {
    /// <summary>Holds when all hold, like a sequence.</summary>
    All,

    /// <summary>Holds when at least one holds, like a selector.</summary>
    Any,

    /// <summary>Holds when none holds.</summary>
    None,
}
