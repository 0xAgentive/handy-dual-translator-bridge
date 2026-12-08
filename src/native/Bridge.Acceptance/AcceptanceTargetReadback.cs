namespace HandyLocalChromeTranslatorBridge.Acceptance;

public sealed record AcceptanceTargetReadbackResult(
    bool ObjectiveReadback,
    string BeforeHmac,
    string AfterHmac,
    string? DeltaHmac,
    int DeltaChars,
    int LogicalInsertionCount);

public static class AcceptanceTargetReadback
{
    public static AcceptanceTargetReadbackResult Analyze(
        string fingerprintKey,
        string before,
        string after,
        string? expectedResultHmac,
        int? expectedResultChars,
        bool lateDeltaObserved)
    {
        var normalizedBefore = AcceptanceFingerprint.Normalize(before);
        var normalizedAfter = AcceptanceFingerprint.Normalize(after);
        var beforeHmac = AcceptanceFingerprint.Compute(fingerprintKey, normalizedBefore);
        var afterHmac = AcceptanceFingerprint.Compute(fingerprintKey, normalizedAfter);
        if (!normalizedAfter.StartsWith(normalizedBefore, StringComparison.Ordinal))
        {
            return new AcceptanceTargetReadbackResult(
                false, beforeHmac, afterHmac, null, 0, 0);
        }

        var delta = normalizedAfter[normalizedBefore.Length..];
        if (delta.Length == 0)
        {
            return new AcceptanceTargetReadbackResult(
                true, beforeHmac, afterHmac, null, 0, 0);
        }

        var deltaHmac = AcceptanceFingerprint.Compute(fingerprintKey, delta);
        var insertionCount = CountLogicalInsertions(
            fingerprintKey, delta, expectedResultHmac, expectedResultChars);
        if (lateDeltaObserved)
        {
            insertionCount = Math.Max(2, insertionCount);
        }
        return new AcceptanceTargetReadbackResult(
            true, beforeHmac, afterHmac, deltaHmac, delta.Length, insertionCount);
    }

    private static int CountLogicalInsertions(
        string fingerprintKey,
        string delta,
        string? expectedResultHmac,
        int? expectedResultChars)
    {
        if (!AcceptanceFingerprint.IsFingerprint(expectedResultHmac) ||
            expectedResultChars is not > 0 || delta.Length % expectedResultChars.Value != 0)
        {
            return 1;
        }

        var candidateCount = delta.Length / expectedResultChars.Value;
        if (candidateCount is < 1 or > 4)
        {
            return Math.Min(4, Math.Max(1, candidateCount));
        }
        for (var index = 0; index < candidateCount; index++)
        {
            var part = delta.Substring(index * expectedResultChars.Value, expectedResultChars.Value);
            if (!string.Equals(
                    AcceptanceFingerprint.Compute(fingerprintKey, part),
                    expectedResultHmac,
                    StringComparison.Ordinal))
            {
                return 1;
            }
        }
        return candidateCount;
    }
}
