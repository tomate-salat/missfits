namespace Misspeak;

/// <summary>What a <see cref="DialogueChoice"/> does once the detour of the option picked is through.</summary>
public enum ChoiceMode {
    /// <summary>Carries on below the choice.</summary>
    Once,

    /// <summary>Offers the choice again; the way out is an end or a <see cref="DialogueLeave"/>.</summary>
    Repeat,

    /// <summary>Offers the choice again without the options already picked; with none left, carries on below.</summary>
    UntilAllPicked,
}
