#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>Verifies that a wallet reward with a stable event ID is applied at most once.</summary>
public static class EconomyEventIdempotencyTests
{
    private const string TestPlayerId = "__economy_event_idempotency_test__";
    private static int _passed;
    private static int _failed;
    private static readonly List<string> Failures = new List<string>();

    public static void RunAll()
    {
        bool passed = RunSuite().Passed;
        if (Application.isBatchMode)
            EditorApplication.Exit(passed ? 0 : 1);
    }

    public static TestSuiteRunResult RunSuite()
    {
        _passed = 0;
        _failed = 0;
        Failures.Clear();
        Debug.Log("===== EconomyEventIdempotencyTests: starting =====");

        var economy = new EconomyService { PublishWalletUpdatedEvents = false };
        economy.ResetWallet(TestPlayerId);
        try
        {
            Test_ReplayingSameEventPaysOnce(economy);
            Test_EmptyEventIdIsRejected(economy);
        }
        catch (Exception exception)
        {
            Fail("Unhandled test exception: " + exception);
        }
        finally
        {
            economy.ResetWallet(TestPlayerId);
        }

        Debug.Log($"===== EconomyEventIdempotencyTests: {_passed} passed, {_failed} failed =====");
        if (_failed > 0)
            Debug.Log("FAILURES:\n - " + string.Join("\n - ", Failures));
        return new TestSuiteRunResult(_passed, _failed, Failures);
    }

    private static void Test_ReplayingSameEventPaysOnce(EconomyService economy)
    {
        const string eventId = "season-1-week-1-player-game";
        bool firstAccepted = economy.TryAddCurrencyOnce(TestPlayerId, 250, 0, 0,
            "game_outcome", eventId, out var firstApplied);
        bool secondAccepted = economy.TryAddCurrencyOnce(TestPlayerId, 250, 0, 0,
            "game_outcome", eventId, out var secondApplied);
        var wallet = economy.GetWallet(TestPlayerId, false);
        var transactions = economy.GetRecentTransactions(TestPlayerId, 20).ToList();

        Assert(firstAccepted && firstApplied, "First event: applies the wallet reward");
        Assert(secondAccepted && !secondApplied, "Replay: succeeds as a no-op instead of paying again");
        AssertEqual(250, wallet.coins, "Replay: wallet contains one reward only");
        AssertEqual(1, transactions.Count(transaction => transaction.event_id == eventId),
            "Replay: transaction ledger contains one event entry");
    }

    private static void Test_EmptyEventIdIsRejected(EconomyService economy)
    {
        bool accepted = economy.TryAddCurrencyOnce(TestPlayerId, 20, 0, 0,
            "game_outcome", string.Empty, out var applied);
        Assert(!accepted && !applied, "Invalid event: empty event ID cannot add coins");
    }

    private static void Assert(bool condition, string message)
    {
        if (condition)
        {
            _passed++;
            Debug.Log("[EconomyEventIdempotencyTests] PASS: " + message);
            return;
        }

        _failed++;
        Failures.Add(message);
        Debug.LogError("[EconomyEventIdempotencyTests] FAIL: " + message);
    }

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        Assert(EqualityComparer<T>.Default.Equals(expected, actual),
            $"{message} (expected: {expected}; actual: {actual})");
    }

    private static void Fail(string message)
    {
        _failed++;
        Failures.Add(message);
        Debug.LogError("[EconomyEventIdempotencyTests] FAIL: " + message);
    }
}
#endif
