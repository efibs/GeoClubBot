namespace Constants;

public class ComponentIds
{
    public const string GeoGuessrAccountLinkingCompleteOneTimePasswordTextInputId =
        "gg-acc-link-otp-input";
    public const string GeoGuessrAccountLinkingCompleteModalId =
        "gg-acc-link-modal";
    public const string GeoGuessrAccountLinkingCompleteButtonId =
        "gg-acc-link-complete-btn";
    public const string GeoGuessrAccountLinkingCancelButtonId =
        "gg-acc-link-cancel-btn";

    /// <summary>Goes ahead with what the bot asked about: <c>confirm-yes:{questionId}</c>.</summary>
    public const string ConfirmYesButtonId = "confirm-yes";

    /// <summary>Drops what the bot asked about: <c>confirm-cancel:{questionId}</c>.</summary>
    public const string ConfirmCancelButtonId = "confirm-cancel";

    public const string AiFeedbackCommentModalId =
        "ai-feedback-modal";
    public const string AiFeedbackCommentTextInputId =
        "ai-feedback-comment-input";

    public const string ClubChatForwardModalId =
        "club-chat-forward-modal";
    public const string ClubChatForwardTextInputId =
        "club-chat-forward-text";
    public const string ClubChatForwardClubsInputId =
        "club-chat-forward-clubs";

    public const string RevokeAllStrikesModalId =
        "revoke-all-strikes-modal";
    public const string RevokeAllStrikesConfirmTextInputId =
        "revoke-all-strikes-confirm-input";

    public const string CountryChallengeImportStandingsModalId =
        "country-challenge-import-modal";
    public const string CountryChallengeImportStandingsTextInputId =
        "country-challenge-import-input";

    /// <summary>The self-judged buttons of the quiz before #491, still on old messages.</summary>
    public const string AiQuizRightButtonId = "ai-quiz-right";

    /// <summary>The self-judged buttons of the quiz before #491, still on old messages.</summary>
    public const string AiQuizWrongButtonId = "ai-quiz-wrong";

    public const string AiQuizAgainButtonId = "ai-quiz-again";

    /// <summary>An answer to a quiz question: <c>ai-quiz-pick:{roundId}:{option}</c>.</summary>
    public const string AiQuizPickButtonId = "ai-quiz-pick";

    /// <summary>Shows a quiz question's answer early: <c>ai-quiz-reveal:{roundId}</c>.</summary>
    public const string AiQuizRevealButtonId = "ai-quiz-reveal";
    public const string AiQuizSeriesStopButtonId = "ai-quiz-series-stop";

    /// <summary>An answer to a private practice question (#579): <c>ai-quiz-practice-pick:{roundId}:{option}</c>.</summary>
    public const string AiQuizPracticePickButtonId = "ai-quiz-practice-pick";

    /// <summary>The next practice question (#579), with the filters of <see cref="AiQuizAgainButtonId"/>: <c>ai-quiz-practice-next:{filters}</c>.</summary>
    public const string AiQuizPracticeNextButtonId = "ai-quiz-practice-next";

    /// <summary>Flags a quiz question as bad (#582): <c>ai-quiz-report:{roundId}</c>, which offers the reasons.</summary>
    public const string AiQuizReportButtonId = "ai-quiz-report";

    /// <summary>A reason for a report: <c>ai-quiz-report-reason:{roundId}:{reason}</c>.</summary>
    public const string AiQuizReportReasonButtonId = "ai-quiz-report-reason";

    /// <summary>An admin retires a quiz question: <c>ai-quiz-retire:{chunkId}:{kind}</c>.</summary>
    public const string AiQuizRetireButtonId = "ai-quiz-retire";

    /// <summary>An admin asks a retired quiz question again: <c>ai-quiz-reinstate:{chunkId}:{kind}</c>.</summary>
    public const string AiQuizReinstateButtonId = "ai-quiz-reinstate";

    /// <summary>An admin's review of quiz questions (#585): <c>ai-quiz-review:{action}:{queue}:{position}:{chunkId}:{kind}</c>.</summary>
    public const string AiQuizReviewButtonId = "ai-quiz-review";

    public const string SelfRolesSelectButtonId =
        "self-roles-select-btn";
    public const string SelfRolesSelectMenuId =
        "self-roles-select-menu";

    /// <summary>Ends a member's mission board subscription, under its DMs.</summary>
    public const string MissionBoardUnsubscribeButtonId = "board-alerts-off";

    /// <summary>Under <c>/club-stats board</c>: shows the clicking member their board alerts.</summary>
    public const string MissionBoardAlertsButtonId = "board-alerts";

    /// <summary>Sets the clicking member's board alerts: <c>board-alerts-set:{always|once|off}</c>.</summary>
    public const string MissionBoardAlertsSetButtonId = "board-alerts-set";

    /// <summary>The feature menu under <c>/help</c>.</summary>
    public const string HelpFeatureMenuId = "help-feature";

    /// <summary>Turns a <c>/help</c> page: <c>help-page:{featureKey}:{page}</c>.</summary>
    public const string HelpPageButtonId = "help-page";

    /// <summary>Publishes release notes for members: <c>release-notes-publish:{id}</c>.</summary>
    public const string ReleaseNotesPublishButtonId = "release-notes-publish";

    /// <summary>Opens the form to edit release notes: <c>release-notes-edit:{id}</c>.</summary>
    public const string ReleaseNotesEditButtonId = "release-notes-edit";

    /// <summary>Has the AI write release notes again: <c>release-notes-regenerate:{id}</c>.</summary>
    public const string ReleaseNotesRegenerateButtonId = "release-notes-regenerate";

    /// <summary>Throws release notes away: <c>release-notes-discard:{id}</c>.</summary>
    public const string ReleaseNotesDiscardButtonId = "release-notes-discard";

    /// <summary>The form editing release notes: <c>release-notes-edit-modal:{id}</c>.</summary>
    public const string ReleaseNotesEditModalId = "release-notes-edit-modal";

    public const string ReleaseNotesTextInputId = "release-notes-text";
}
