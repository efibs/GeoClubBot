using Configuration;

namespace UseCases.UseCases.DailyMissionReminder;

/// <summary>The words of a reminder, for the reminder itself and for the example shown when it is set up.</summary>
public static class ReminderMessage
{
    /// <summary>
    /// The longest reminder sent. Only a text repeating the placeholder many times gets there; Discord would
    /// refuse it above 2000 characters, and a confirmation has words of its own around it.
    /// </summary>
    public const int MaxLength = 1400;

    private const string Placeholder = "{{outstanding_text}}";

    // The reminder used to carry a second placeholder for the mission list, which is now part of the
    // outstanding text. Messages stored back then still contain it, so it maps onto the same text.
    private const string LegacyPlaceholder = "{{mission_text}}";

    /// <summary>
    /// The member's own text, or the default one, with what they still owe put in. A text of their own
    /// without the placeholder has it added below, so that every reminder says what is left to do.
    /// </summary>
    public static string Render(string? customMessage, string outstandingText, DailyMissionReminderConfiguration config)
    {
        var isCustom = !string.IsNullOrWhiteSpace(customMessage);
        var template = isCustom ? customMessage! : config.DefaultMessage;

        if (isCustom && !template.Contains(Placeholder) && !template.Contains(LegacyPlaceholder))
        {
            template = $"{template.Trim()}\nStill to do today: {Placeholder}";
        }

        var message = template
            .Replace(Placeholder, outstandingText)
            .Replace(LegacyPlaceholder, outstandingText)
            .Trim();

        return message.Length <= MaxLength ? message : $"{message[..(MaxLength - 1)]}…";
    }

    /// <summary>
    /// Ends a confirmation with the reminder as it will read; empty without an example. The quote runs to
    /// the end of the message, so nothing may follow it.
    /// </summary>
    public static string QuoteExample(string? example) =>
        example is null ? string.Empty : $"\n\nOn a day with everything still to do, it reads like this:\n>>> {example}";
}
