using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Gve.Text.Test;

/// <summary>
/// Tests running random sequences of operations, both valid and invalid, and
/// comparing the results with those of an independent model. In this model
/// each version is just a list of node IDs with the features of each node,
/// so that it shares nothing with the chain's links.
/// </summary>
public sealed class CharChainModelTest
{
    private const int OPERATION_COUNT = 20;

    /// <summary>
    /// The expected state of a version.
    /// </summary>
    private sealed class Version
    {
        public List<int> Ids { get; init; } = [];

        // persistent features as ID + space + NAME=VALUE
        public HashSet<string> Features { get; init; } = [];

        public Version Clone() => new()
        {
            Ids = [.. Ids],
            Features = [.. Features]
        };
    }

    /// <summary>
    /// An operation with its expected outcome.
    /// </summary>
    private sealed class Expectation
    {
        public string Dsl { get; set; } = "";
        public bool IsValid { get; set; } = true;
        public List<int> Ids { get; set; } = [];
        public List<int> Targets { get; set; } = [];
        public int AddedCount { get; set; }
        public bool IsDelete { get; set; }
    }

    private static string GetState(ChainOperationContext<char> context) =>
        string.Join("\n", context.Chain.Links) + "\n" +
        string.Join("\n", context.Chain.Nodes) + "\n" +
        context.DumpFeatures() + context.DumpFeatures(true) +
        $"{context.LastTag} {context.Steps.Count}";

    private static Expectation GetOperation(Random random, List<int> ids,
        int maxId)
    {
        int n = ids.Count;
        int a = random.Next(n), b = random.Next(n);
        int run = random.Next(1, Math.Min(6, n - a) + 1);
        int toRun = random.Next(1, Math.Min(4, n - b) + 1);

        // sometimes exceed the end of the text, or pick any node, which
        // might not be in the version, or not exist at all
        if (random.Next(15) == 0) run = n - a + 1;
        string at = random.Next(2) == 0 ? $"@{a}" : $"{ids[a]}";
        string to = random.Next(2) == 0 ? $"@{b}" : $"{ids[b]}";
        bool missing = false;
        if (random.Next(10) == 0)
        {
            int id = random.Next(0, maxId + 2);
            at = $"{id}";
            a = ids.IndexOf(id);
            missing = a == -1;
            if (missing) a = 0;
        }

        Expectation e = new() { IsValid = !missing && a + run <= n };
        List<int> range = [.. ids.Skip(a).Take(run)];
        List<int> rest = [.. ids.Except(range)];
        string value = "XYZW"[..random.Next(1, 5)];
        List<int> added = [.. Enumerable.Range(maxId + 1, value.Length)];
        e.Targets = range;

        switch (random.Next(8))
        {
            case 0:
                e.Dsl = $"{at}x{run}-";
                e.IsDelete = true;
                e.Ids = rest;
                break;
            case 1:
                e.Dsl = $"{at}x{run}=\"{value}\"";
                e.Ids = rest;
                e.Ids.InsertRange(a, added);
                e.Targets = added;
                e.AddedCount = added.Count;
                break;
            case 2:
            case 3:
                bool before = random.Next(2) == 0;
                e.Dsl = $"{at}+{(before ? "[" : "]")}\"{value}\"";
                e.IsValid = !missing;
                e.Ids = [.. ids];
                e.Ids.InsertRange(before ? a : a + 1, added);
                e.Targets = added;
                e.AddedCount = added.Count;
                break;
            case 4:
            case 5:
                bool moveBefore = random.Next(2) == 0;
                e.Dsl = $"{at}x{run}>{(moveBefore ? "[" : "]")}{to}";
                e.IsValid &= !range.Contains(ids[b]);
                if (e.IsValid)
                {
                    e.Ids = rest;
                    e.Ids.InsertRange(rest.IndexOf(ids[b])
                        + (moveBefore ? 0 : 1), range);
                }
                break;
            case 6:
                e.Dsl = $"{at}x{run}<>{to}x{toRun}";
                List<int> range2 = [.. ids.Skip(b).Take(toRun)];
                e.IsValid &= !range.Intersect(range2).Any();
                if (e.IsValid)
                {
                    (List<int> first, List<int> second) = a < b
                        ? (range, range2) : (range2, range);
                    int start2 = Math.Max(a, b);
                    int end1 = Math.Min(a, b) + first.Count;
                    e.Ids = [.. ids.Take(Math.Min(a, b)), .. second,
                        .. ids.Take(start2).Skip(end1), .. first,
                        .. ids.Skip(start2 + second.Count)];
                    e.Targets = [.. range, .. range2];
                }
                break;
            default:
                // annotations might target nodes of previous versions too:
                // here this is not predicted
                if (!e.IsValid) at = $"{ids[a]}";
                e.Targets = [.. ids.Skip(a).Take(run)];
                e.IsValid = a + run <= n;
                e.Dsl = $"{at}x{run}:";
                // beyond the end there is nothing to follow in any version
                if (!e.IsValid) e.Dsl = $"{maxId + 1}x{run}:";
                e.Ids = [.. ids];
                break;
        }
        return e;
    }

    private static void AssertVersions(ChainOperationContext<char> context,
        Dictionary<string, Version> versions, string history)
    {
        Chain<char> chain = context.Chain;
        // a version which became empty is listed only if it has own nodes
        HashSet<string> tags = [.. chain.GetDistinctTags()];
        Assert.True(tags.IsSubsetOf(versions.Keys), "tags " + history);
        Assert.True(tags.IsSupersetOf(versions
            .Where(p => p.Value.Ids.Count > 0).Select(p => p.Key)),
            "tags " + history);

        foreach ((string tag, Version version) in versions)
        {
            string message = $"{tag}: {history}";
            Assert.True(version.Ids.SequenceEqual(
                chain.GetTagNodes(tag).Select(n => n.Id)), "nodes " + message);

            // no unused links, and the path is the same in both directions
            int count = version.Ids.Count;
            Assert.True((count == 0 ? 0 : count + 1) ==
                chain.GetLinkCount(tag), "links " + message);
            Assert.Equal(count, chain.GetNodeCount(tag));
            List<int> reversed = [];
            for (ChainNode<char>? n = chain.GetLastNode(tag); n != null;
                n = chain.GetPreviousNode(tag, n))
            {
                reversed.Add(n.Id);
            }
            reversed.Reverse();
            Assert.True(version.Ids.SequenceEqual(reversed),
                "backwards " + message);

            HashSet<string> features = [.. context.GetTagNodeFeatures(tag)
                .SelectMany(p => p.Value
                    .Where(f => !f.Name.StartsWith('$'))
                    .Select(f => $"{p.Key} {f.Name}={f.Value}"))];
            Assert.True(version.Features.SetEquals(features),
                "features " + message);
        }
    }

    // features which are not inherited: they refer to the last operation
    private static void AssertTraces(ChainOperationContext<char> context,
        Expectation e, List<int> inputIds, string outputTag, string opId,
        string history)
    {
        HashSet<int> GetIds(Func<Feature, bool> match) =>
            [.. context.GetTagNodeFeatures(outputTag)
                .Where(p => p.Value.Any(f => match(f) &&
                    f.Value!.StartsWith(opId + " ", StringComparison.Ordinal)))
                .Select(p => p.Key)];

        if (e.IsDelete)
        {
            int start = inputIds.IndexOf(e.Targets[0]);
            int end = start + e.Targets.Count;
            Assert.True(GetIds(f =>
                f.Name == OperationFeature.F_TRACE_LEFT_ANCHOR).SetEquals(
                start > 0 ? [inputIds[start - 1]] : []), "left " + history);
            Assert.True(GetIds(f =>
                f.Name == OperationFeature.F_TRACE_RIGHT_ANCHOR).SetEquals(
                end < inputIds.Count ? [inputIds[end]] : []),
                "right " + history);
        }
        else
        {
            Assert.True(GetIds(f => f.Name is OperationFeature.F_TRACE_SEG_OUT
                or OperationFeature.F_TRACE_SEG2_OUT).SetEquals(e.Targets),
                "traces " + history);
        }
    }

    /// <summary>
    /// Runs a random sequence of operations comparing the chain with the
    /// model after each of them.
    /// </summary>
    /// <param name="seed">The random seed.</param>
    /// <returns>Count of valid and invalid operations.</returns>
    public static (int valid, int invalid) Run(int seed)
    {
        Random random = new(seed);
        string text = string.Concat(Enumerable.Range(0, random.Next(1, 30))
            .Select(_ => "abcde \n"[random.Next(7)]));
        ChainOperationContext<char> context = TestHelper.GetContext(text);
        context.LastTag = "v0";
        Dictionary<string, Version> versions = new()
        {
            ["v0"] = new Version
            {
                Ids = [.. Enumerable.Range(1, text.Length)]
            }
        };
        int maxId = text.Length, valid = 0, invalid = 0;
        string history = $"seed {seed} '{text}'";

        for (int i = 0; i < OPERATION_COUNT; i++)
        {
            // input: the last version or any other one
            string inputTag = random.Next(3) == 0
                ? versions.Keys.ElementAt(random.Next(versions.Count))
                : context.LastTag;
            Version input = versions[inputTag];
            if (input.Ids.Count == 0)
            {
                inputTag = versions.Keys.Last(
                    k => versions[k].Ids.Count > 0 || k == "v0");
                input = versions[inputTag];
                if (input.Ids.Count == 0) break;
            }

            Expectation e = GetOperation(random, input.Ids, maxId);

            // output: in place, default, custom, or already existing
            string outputTag = "";
            switch (random.Next(8))
            {
                case 0:
                case 1:
                    outputTag = inputTag;
                    break;
                case 2:
                    // a tag which is the prefix of another one
                    outputTag = $"{inputTag}_{i}";
                    break;
                case 3:
                    outputTag = versions.Keys.ElementAt(
                        random.Next(versions.Count));
                    if (outputTag != inputTag) e.IsValid = false;
                    break;
            }

            string opId = $"op{i}";
            string dsl = $"({inputTag}:{outputTag}) {e.Dsl} [f{i}=x]";
            history += $" | {dsl}";
            CharChainOperation operation =
                CharChainOperation.Parse<CharChainOperation>(dsl);
            operation.Id = opId;

            if (!e.IsValid)
            {
                string state = GetState(context);
                try
                {
                    operation.Execute(context);
                    Assert.Fail("not failed: " + history);
                }
                catch (InvalidOperationException)
                {
                    Assert.True(state == GetState(context),
                        "state changed: " + history);
                }
                invalid++;
                continue;
            }

            try
            {
                operation.Execute(context);
            }
            catch (Exception ex)
            {
                Assert.Fail($"{ex.Message}: {history}");
            }
            valid++;
            maxId += e.AddedCount;

            // a default output tag must be new
            if (outputTag.Length == 0)
            {
                outputTag = context.LastTag;
                Assert.False(versions.ContainsKey(outputTag), history);
            }
            Assert.Equal(outputTag, context.LastTag);

            // update the model
            List<int> inputIds = input.Ids;
            Version output = outputTag == inputTag ? input : input.Clone();
            output = new Version { Ids = e.Ids, Features = output.Features };
            for (int j = 0; j < e.Targets.Count; j++)
            {
                int id = e.Targets[j];
                output.Features.Add($"{id} f{i}=x");
                if (e.AddedCount > 0) output.Features.Add($"{id} opid={opId}");
                if (e.IsDelete)
                {
                    output.Features.Add(string.Create(
                        CultureInfo.InvariantCulture,
                        $"{id} del={opId} {inputTag}:{outputTag} {j + 1}"));
                }
            }
            versions[outputTag] = output;

            AssertVersions(context, versions, history);
            AssertTraces(context, e, inputIds, outputTag, opId, history);
            Assert.Equal(string.Concat(e.Ids.Select(
                id => context.Chain.FindNode(id)!.Data)),
                context.Steps[^1].Result);
        }
        return (valid, invalid);
    }

    [Fact]
    public void Execute_RandomOperations_MatchModel()
    {
        int valid = 0, invalid = 0;
        for (int seed = 0; seed < 300; seed++)
        {
            (int v, int i) = Run(seed);
            valid += v;
            invalid += i;
        }

        // ensure that both cases are well represented
        Assert.True(valid > 2000, $"valid: {valid}");
        Assert.True(invalid > 500, $"invalid: {invalid}");
    }
}
