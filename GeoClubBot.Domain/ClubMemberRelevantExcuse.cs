using Utilities;

namespace Entities;

public record ClubMemberRelevantExcuse(string MemberNickname, TimeRange ExcuseTimeRange, bool IsUpcoming, bool IsPrevious = false);
