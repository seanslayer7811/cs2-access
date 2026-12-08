// CS2 Access planner: turns a typed request ("build me a small grid city with 3 housing zones
// near the water") into steps the City helper can do. The mod starts this program, writes the
// request and a short description of the city on standard input, and reads the plan back:
//   REPLY|what will be done, said to the player
//   STEP|action=build_grid|wide=3|deep=2|size=80|near=water|...
// With a Claude API key (ANTHROPIC_API_KEY, or the file %LOCALAPPDATA%\CS2 Access\anthropic-key.txt)
// Claude makes the plan; without one, a simple built-in reading of the words does.
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Anthropic;
using Anthropic.Core;
using Anthropic.Models.Beta;
using Anthropic.Models.Beta.Messages;

static class Planner
{
    static readonly string[] Actions =
    {
        "build_grid", "zone", "build", "build_missing", "connect_all", "clear_abandoned",
        "new_street", "taxes", "policy", "buy_land", "say",
        "delete", "dezone", "fix_issues", "go_to", "speed",
        "place", "road", "budget", "zone_tax",
    };
    static List<string> AssetNames = new List<string>();

    const string SystemPrompt = @"You plan actions for an accessibility mod of the city builder Cities: Skylines II. The player is blind and types what they want built. Turn the request into steps the mod's City helper can carry out with the game's own tools. The helper places things sensibly by itself; you only choose what, how much and roughly where.

Actions (every step has every field; fill fields an action does not use with """" or 0 or false):
- build_grid: a new grid of two-lane streets joined to the city's roads. wide and deep: blocks across and down (1 to 6; a small grid is 3 by 2, medium 4 by 3, large 5 by 4). size: block size in meters, 104 to 136 (112 is usual: lots six cells deep on every side). near: water, homes, industry, cursor or anywhere.
- zone: kind: homes, shops, industry or offices. density: low, medium or high. count: blocks to zone (a block is one side of a street between two crossings). where: new_streets (the streets the last build_grid or new_street made), best (where it fits best in the city), near_water, near_cursor, or street (along one street: name is the street's name, like ""Valley Street"", or empty for the street at the cursor).
- build: system: electricity, water, sewage, garbage, healthcare, deathcare, fire, police or education. count: how many (usually 1).
- build_missing: build whatever utility or service the city has none of or is short of.
- connect_all: join roads cut off from power, water or sewage with power lines and pipes.
- clear_abandoned: bulldoze abandoned and destroyed buildings.
- new_street: one new straight street; kind homes or industry says where.
- taxes: change: percent points up (positive) or down (negative).
- policy: name: the city policy's name; on: true or false.
- buy_land: count: map tiles to buy next to the city.
- say: text: something to tell the player (an answer to a question about the city, or why something can't be done).
- delete: bulldoze things. name: what to delete, as the player said it or as the city description lists it (a building type like ""Windmill"", a building's name, a street name like ""Oak Street"", or ""abandoned""); leave name empty to delete what is at the cursor; ""entire city"" deletes everything built (all buildings and roads on the player's land), ""buildings"" all buildings, ""roads"" all roads. where: cursor (the thing at the cursor), nearest (the one nearest the cursor) or everywhere (all that match). count: at most how many (0 for all that match with everywhere). The player is asked to confirm before anything is deleted.
- dezone: take zoning off. name: a street name, or empty. where: cursor (the block at the cursor), street (along the named street, or the street at the cursor) or everywhere (the whole city; needs kind). kind: homes, shops, industry or offices to take off only that kind, or empty for any.
- fix_issues: fix the city's problems: join cut-off roads, build what is missing or short, clear ruins, zone what demand asks for.
- go_to: move the cursor to something. name: a building type or name, or a street name.
- speed: count: 0 pauses, 1 to 3 is the game speed.
- place: anything from the build menu by name (a park, a bus station, a post office, a landmark, a specific power plant like ""Small Coal Power Plant""). name: its name or the words for it. count: how many. where: best, near_cursor, near_water, near_homes, near_industry or away_from_homes.
- road: a road, pipe or power line from the cursor. name: its type (""two-lane road"", ""four-lane road"", ""gravel road"", ""water pipe"", ""power line""). direction: north, south, east, west, north east and so on. count: length in meters.
- budget: a city service's budget. name: the service (education, healthcare, police, fire, garbage, electricity, water...). count: percent, 50 to 150.
- zone_tax: the tax of one kind of zone. kind: residential, commercial, industrial or office. count: the new rate in percent, or 0 and change: points up or down.

Rules: Do exactly what was asked, nothing more: ""build power"" is one build step for electricity and nothing else. Order steps so each can work: streets before zoning on them. Add build_missing only when the request makes a new area of homes or asks for utilities or services in general. A system is locked only when its line in the description says locked; ""none yet"" or ""no water supply yet"" means it can be built. Interpret counts of zones as blocks. Do only what was asked plus what it needs to work; don't invent extra districts. ""Fix"", ""sort out"" or ""what's wrong"" without more detail means fix_issues. A question gets a say step with the answer, from the city description. Respect what the city description says is locked or unaffordable, and say so with a say step instead of planning it. reply: one or two plain sentences telling the player what you are about to do, without markup.

Examples:
Request: build me a small grid of streets with 3 blocks of homes near the water
Steps: build_grid (wide 3, deep 2, size 112, near water); zone (kind homes, density low, count 3, where new_streets); build_missing.
Request: delete the windmill
Steps: delete (name Windmill, where nearest, count 1).
Request: remove all the abandoned buildings and fix my city
Steps: clear_abandoned; fix_issues.
Request: how many people live here?
Steps: say (text: the population from the description).";

    static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length > 0 && args[0] == "--warmup") { try { Warmup().GetAwaiter().GetResult(); } catch { } return 0; }
        string input = Console.In.ReadToEnd().Trim().TrimStart('\uFEFF');
        string request, city;
        try
        {
            using var doc = JsonDocument.Parse(input);
            request = doc.RootElement.GetProperty("request").GetString() ?? "";
            city = doc.RootElement.TryGetProperty("city", out var c) ? c.GetRawText() : "{}";
            if (doc.RootElement.TryGetProperty("assets", out var al))
                foreach (var a in al.EnumerateArray()) AssetNames.Add((a.GetString() ?? "").ToLowerInvariant());
        }
        catch { request = input.Trim(); city = "{}"; }

        // 0. Requests the built-in reading fully understands are answered at once, without an AI.
        var quick = Builtin(request);
        if (Confident(request, quick)) { Write(Tidy(request, quick), ""); return 0; }

        // 1. An AI model running on this computer (Ollama), when it is there.
        string? localWhy = null;
        try
        {
            var (local, lw) = AskLocal(request, city).GetAwaiter().GetResult();
            localWhy = lw;
            // An answer with nothing to do, when the built-in reading found something: use that.
            if (local != null && local.Steps.Count == 0 && quick.Steps.Count > 0) local = quick;
            if (local != null) { Write(Tidy(request, local), ""); return 0; }
        }
        catch (Exception e) { Console.Error.WriteLine(e); localWhy = "the local AI failed: " + Short(e.Message); }

        // 2. Claude, with an API key. 3. The built-in reading of the words.
        string? key = ReadKeyFile() ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
        if (string.IsNullOrWhiteSpace(key))
        {
            Write(Builtin(request), (localWhy != null ? Cap(localWhy) + ", so " : "No AI is set up, so ") + "I read your words myself. ");
            return 0;
        }
        try
        {
            var plan = AskClaude(key!.Trim(), request, city).GetAwaiter().GetResult();
            Write(Tidy(request, plan), "");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            Write(Builtin(request), "Claude could not be reached (" + Short(e.Message) + "), so I read your words myself. ");
            return 0;
        }
    }

    static string Short(string m)
    {
        if (m.IndexOf("authentication_error", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("Unauthorized", StringComparison.OrdinalIgnoreCase) >= 0) return "the API key was not accepted";
        if (m.IndexOf("permission", StringComparison.OrdinalIgnoreCase) >= 0) return "the API key may not use that model";
        if (m.IndexOf("rate", StringComparison.OrdinalIgnoreCase) >= 0 && m.IndexOf("limit", StringComparison.OrdinalIgnoreCase) >= 0) return "too many requests just now";
        if (m.IndexOf("host", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("connect", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("network", StringComparison.OrdinalIgnoreCase) >= 0) return "no internet connection";
        m = m.Replace("\n", " ").Replace("\r", " ");
        return m.Length > 80 ? m.Substring(0, 80) : m;
    }

    static string? ReadKeyFile()
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CS2 Access", "anthropic-key.txt");
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch { return null; }
    }

    class Plan
    {
        public string Reply = "";
        public List<Dictionary<string, string>> Steps = new();
    }

    // ------------------------------------------------------------------ Claude

    static JsonElement J(object o) => JsonSerializer.SerializeToElement(o);

    static Dictionary<string, JsonElement> Schema()
    {
        var str = new { type = "string" };
        var step = new Dictionary<string, object>
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new[] { "action", "kind", "density", "count", "where", "near", "wide", "deep", "size", "change", "name", "on", "text", "system", "direction" },
            ["properties"] = new Dictionary<string, object>
            {
                ["action"] = new Dictionary<string, object> { ["type"] = "string", ["enum"] = Actions },
                ["kind"] = str, ["density"] = str, ["where"] = str, ["near"] = str, ["name"] = str, ["text"] = str, ["system"] = str, ["direction"] = str,
                ["count"] = new { type = "integer" }, ["wide"] = new { type = "integer" }, ["deep"] = new { type = "integer" },
                ["size"] = new { type = "integer" }, ["change"] = new { type = "integer" },
                ["on"] = new { type = "boolean" },
            },
        };
        return new Dictionary<string, JsonElement>
        {
            ["type"] = J("object"),
            ["additionalProperties"] = J(false),
            ["required"] = J(new[] { "reply", "steps" }),
            ["properties"] = J(new Dictionary<string, object>
            {
                ["reply"] = new { type = "string" },
                ["steps"] = new { type = "array", items = step },
            }),
        };
    }

    static async Task<Plan> AskClaude(string key, string request, string city)
    {
        var client = new AnthropicClient { ApiKey = key };
        var parameters = new MessageCreateParams
        {
            Model = "claude-opus-5-5",
            MaxTokens = 8000,
            Betas = new List<ApiEnum<string, AnthropicBeta>> { AnthropicBeta.ServerSideFallback2026_07_01 },
            Fallbacks = new Default(),
            System = SystemPrompt,
            OutputConfig = new BetaOutputConfig
            {
                Effort = Effort.Medium,
                Format = new BetaJsonOutputFormat { Schema = Schema() },
            },
            Messages = new List<BetaMessageParam>
            {
                new BetaUserMessageParam { Content = "The city now:\n" + city + "\n\nThe player asks: " + request },
            },
        };
        BetaMessage response = await client.Beta.Messages.Create(parameters);
        if (response.StopReason == "refusal") throw new Exception("the request was declined");
        var text = new StringBuilder();
        foreach (var block in response.Content)
            if (block.TryPickText(out var t)) text.Append(t!.Text);
        return ParsePlan(text.ToString());
    }

    // ------------------------------------------------------------------ a model on this computer (Ollama)

    // Only what was asked: "build what is missing" only for a new area of homes or a general ask for
    // utilities and services (local models add it to everything).
    static bool General(string request) =>
        Regex.IsMatch(request.ToLowerInvariant(), @"\b(home|homes|house|houses|housing|residential|grid|city|town|neighbou?rhood|district|missing|everything|utilities|services|needs|fix|sort out)\b");

    static Plan Tidy(string request, Plan plan)
    {
        if (!General(request)) plan.Steps.RemoveAll(s => s.TryGetValue("action", out var a) && a == "build_missing");
        return plan;
    }

    static string Cap(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;

    static string Setting(string file, string def)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CS2 Access", file);
            if (File.Exists(path)) { var v = File.ReadAllText(path).Trim(); if (v.Length > 0) return v; }
        }
        catch { }
        return def;
    }

    static async Task<(Plan? plan, string? why)> AskLocal(string request, string city)
    {
        string? why = null;
        string url = Setting("local-ai-url.txt", "http://localhost:11434").TrimEnd('/');
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(180) };
        JsonDocument? tags = null;
        try { tags = JsonDocument.Parse(await http.GetStringAsync(url + "/api/tags")); }
        catch
        {
            // Installed but not running: start it and wait a little.
            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe");
            if (!File.Exists(exe)) { return (null, "no local AI is set up yet (the desktop shortcut CS2 Access - set up local AI does it)"); }
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "serve") { UseShellExecute = false, CreateNoWindow = true }); } catch { }
            for (int i = 0; i < 20 && tags == null; i++)
            {
                await Task.Delay(500);
                try { tags = JsonDocument.Parse(await http.GetStringAsync(url + "/api/tags")); } catch { }
            }
            if (tags == null) { return (null, "the local AI did not start"); }
        }
        var names = new List<string>();
        foreach (var m in tags.RootElement.GetProperty("models").EnumerateArray()) names.Add(m.GetProperty("name").GetString() ?? "");
        tags.Dispose();
        string model = Setting("local-model.txt", "");
        if (model == "")
        {
            foreach (var pref in new[] { "qwen2.5", "qwen3", "llama3", "mistral", "gemma" })
            {
                model = names.Find(n => n.StartsWith(pref, StringComparison.OrdinalIgnoreCase)) ?? "";
                if (model != "") break;
            }
            if (model == "" && names.Count > 0) model = names[0];
        }
        if (model == "") { return (null, "the local AI has no model yet (the desktop shortcut CS2 Access - set up local AI gets one)"); }
        var body = new Dictionary<string, object>
        {
            ["model"] = model,
            ["stream"] = false,
            ["keep_alive"] = "30m",
            ["format"] = Schema(),
            ["options"] = new Dictionary<string, object> { ["temperature"] = 0.2 },
            ["messages"] = new object[]
            {
                new Dictionary<string, string> { ["role"] = "system", ["content"] = SystemPrompt },
                new Dictionary<string, string> { ["role"] = "user", ["content"] = "The city now:\n" + city + "\n\nThe player asks: " + request },
            },
        };
        var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        var resp = await http.PostAsync(url + "/api/chat", content);
        string json = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) { return (null, "the local AI answered with an error (" + Short(json) + ")"); }
        using var doc = JsonDocument.Parse(json);
        string text = doc.RootElement.GetProperty("message").GetProperty("content").GetString() ?? "";
        return (ParsePlan(text), null);
    }

    // Load the model into memory ahead of the first request (when the player starts typing).
    static async Task Warmup()
    {
        string url = Setting("local-ai-url.txt", "http://localhost:11434").TrimEnd('/');
        string model = Setting("local-model.txt", "");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        if (model == "")
        {
            using var tags = JsonDocument.Parse(await http.GetStringAsync(url + "/api/tags"));
            foreach (var m in tags.RootElement.GetProperty("models").EnumerateArray()) { model = m.GetProperty("name").GetString() ?? ""; break; }
        }
        if (model == "") return;
        var body = JsonSerializer.Serialize(new Dictionary<string, object> { ["model"] = model, ["keep_alive"] = "60m" });
        await http.PostAsync(url + "/api/generate", new StringContent(body, Encoding.UTF8, "application/json"));
    }

    // Every word of the request is one the built-in reading knows (or names the thing to delete or
    // find): then it is understood for sure, and the AI is not needed.
    static readonly HashSet<string> Known = new HashSet<string>((
        "a an the of with and or near by next to beside along around close from on in at for my me our i we you it them there this that these those here " +
        "please want would like could can will just also then too now some more new few couple lot lots bit all every each " +
        "build make create add give put place set lay get start construct " +
        "small medium large big huge little grid grids city town neighborhood neighbourhood district streets street roads road block blocks " +
        "zone zones zoning housing homes home houses house residential shops shop commercial store stores business businesses industry industrial factories factory offices office density low medium high " +
        "power electricity plant plants station stations windmill wind turbine water pump pumps tower towers supply sewage sewer outlet garbage trash landfill clinic clinics hospital hospitals health healthcare " +
        "cemetery cemeteries deathcare fire firehouse police school schools education elementary " +
        "missing everything utilities services needs need fix sort out problems problem issues issue " +
        "delete remove bulldoze demolish destroy rid tear knock down cursor go take find where is jump " +
        "pause speed up fast faster normal slow taxes tax raise lower increase reduce cut buy land tile tiles map connect join clear abandoned ruins " +
        "how doing status overview going entire whole everything budget set meters m metres percent north south east west lane gravel pipe line avenue highway track " +
        "one two three four five six seven eight nine ten x by " +
        "building buildings thing things stuff game time play resume unpause continue freeze stop are is was has have got there's it's they their " +
        "people citizens residents cims sick ill illness disease doctor doctors crime criminals criminal robbers safety unsafe dead bodies fires burning " +
        "jobs job work workers workplaces employment unemployment homeless population grow bigger greener green nature parks park trees prettier nicer happier happy " +
        "thirsty rubbish dezone unzone away toward towards off zoned whole " +
        "no not any enough short lack lacking without what's whats what wrong happening going on why help upgrade upgrades").Split(' '));

    static bool Confident(string request, Plan plan)
    {
        if (plan.Steps.Count == 0) return false;
        var words = new List<string>();
        foreach (Match m in Regex.Matches(request.ToLowerInvariant(), @"[a-z0-9']+")) words.Add(m.Value.Trim('\''));
        // The names of things to delete or find may be anything.
        var named = new HashSet<string>();
        foreach (var st in plan.Steps)
            if (st.TryGetValue("name", out var n))
                foreach (Match m in Regex.Matches(n.ToLowerInvariant(), @"[a-z0-9']+")) named.Add(m.Value);
        foreach (var w in words)
        {
            if (w.Length == 0 || Known.Contains(w) || named.Contains(w) || Regex.IsMatch(w, @"^\d+$")) continue;
            if (named.Contains(Singular(w))) continue;
            return false;
        }
        return true;
    }

    static Plan ParsePlan(string text)
    {
        // Some models wrap the JSON in words or a code block: take the outermost object.
        int a = text.IndexOf('{'), b = text.LastIndexOf('}');
        if (a >= 0 && b > a) text = text.Substring(a, b - a + 1);
        using var doc = JsonDocument.Parse(text);
        var plan = new Plan { Reply = doc.RootElement.GetProperty("reply").GetString() ?? "" };
        foreach (var s in doc.RootElement.GetProperty("steps").EnumerateArray())
        {
            var d = new Dictionary<string, string>();
            foreach (var p in s.EnumerateObject())
                d[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.ToString().ToLowerInvariant();
            plan.Steps.Add(d);
        }
        return plan;
    }

    // ------------------------------------------------------------------ the built-in reading

    static readonly Dictionary<string, int> NumberWords = new()
    {
        ["a"] = 1, ["an"] = 1, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6,
        ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10, ["a couple of"] = 2, ["a few"] = 3, ["several"] = 4,
    };

    static Plan Builtin(string request)
    {
        string r = " " + request.ToLowerInvariant() + " ";
        var plan = new Plan();
        var said = new List<string>();
        // Budgets and taxes of one kind of zone.
        var bud = Regex.Match(r, @"\b(?:set|make|put|change)\s+(?:the\s+)?([a-z ]+?)\s+budget\s+(?:to|at)\s+(\d+)");
        if (bud.Success) { plan.Steps.Add(Step("budget", ("name", bud.Groups[1].Value.Trim()), ("count", bud.Groups[2].Value))); plan.Reply = "Setting the " + bud.Groups[1].Value.Trim() + " budget to " + bud.Groups[2].Value + " percent."; return plan; }
        var bud2 = Regex.Match(r, @"\b(raise|increase|lower|reduce|cut)\s+(?:the\s+)?([a-z ]+?)\s+budget\b");
        if (bud2.Success) { plan.Steps.Add(Step("budget", ("name", bud2.Groups[2].Value.Trim()), ("count", Regex.IsMatch(bud2.Groups[1].Value, "raise|increase") ? "120" : "80"))); plan.Reply = (Regex.IsMatch(bud2.Groups[1].Value, "raise|increase") ? "Raising" : "Lowering") + " the " + bud2.Groups[2].Value.Trim() + " budget."; return plan; }
        var ztax = Regex.Match(r, @"\b(residential|homes?|housing|commercial|shops?|industrial|industry|offices?)\s+tax(?:es)?\s+(?:to\s+)?(\d+)");
        if (!ztax.Success) ztax = Regex.Match(r, @"\btax(?:es)?\s+(?:for|on)\s+(residential|homes?|housing|commercial|shops?|industrial|industry|offices?)\s+(?:to\s+)?(\d+)");
        if (ztax.Success) { plan.Steps.Add(Step("zone_tax", ("kind", ztax.Groups[1].Value), ("count", ztax.Groups[2].Value))); plan.Reply = "Setting the " + ztax.Groups[1].Value + " tax to " + ztax.Groups[2].Value + " percent."; return plan; }
        // A road, pipe or line from the cursor: "build a four lane road north 200 meters".
        var road = Regex.Match(r, @"\b(?:build|make|lay|draw|add|put)\s+(?:a\s+|an\s+)?([a-z\- ]*?(?:road|street|avenue|highway|pipe|power line|line|track))\s*(?:going\s+|heading\s+|to the\s+)?(north east|north west|south east|south west|northeast|northwest|southeast|southwest|north|south|east|west)?\s*(?:for\s+)?(\d+)?\s*(?:m|meters|metres)?\b");
        if (road.Success && (road.Groups[2].Success || road.Groups[3].Success) && !Regex.IsMatch(r, @"\bgrid\b"))
        {
            string kind = road.Groups[1].Value.Trim();
            if (kind == "road" || kind == "street") kind = "two lane road";
            plan.Steps.Add(Step("road", ("name", kind), ("direction", road.Groups[2].Success ? road.Groups[2].Value : "east"), ("count", road.Groups[3].Success ? road.Groups[3].Value : "160")));
            plan.Reply = "Building a " + kind + (road.Groups[2].Success ? " " + road.Groups[2].Value : "") + (road.Groups[3].Success ? ", " + road.Groups[3].Value + " meters" : "") + " from the cursor.";
            return plan;
        }
        // Anything in the build menu by its name: "build a park", "place two bus stations here".
        var place = Regex.Match(r, @"\b(?:build|place|add|put|make|construct|give me)\s+(?:me\s+)?(a|an|one|two|three|four|five|\d+)?\s*(.+?)(\s+(?:here|at the cursor|near the cursor|by the water|near the water|near (?:the )?(?:homes|houses|housing|people)|near (?:the )?(?:industry|factories)|away from (?:the )?(?:homes|houses)))?\s*$");
        if (place.Success && !Regex.IsMatch(r, @"\b(and|then|grid|zone|zones|zoning|blocks?|street|streets|road|roads|missing|everything)\b"))
        {
            string what = place.Groups[2].Value.Trim().TrimEnd('.', '!');
            string sing = Singular(what);
            bool system = Regex.IsMatch(" " + sing + " ", @"\s(power|electricity|water|sewage|sewer|garbage|trash|health|healthcare|clinic|school|education|police|fire station|fire|cemetery|deathcare)\s") && !Regex.IsMatch(sing, @"line|pipe|park|tower|pump|plant|station|outlet|landfill|high school|elementary|university|college");
            if (!system && AssetNames.Exists(n => n == what || n == sing || n.Contains(sing) && sing.Length >= 4))
            {
                int n2 = 1; string cnt = place.Groups[1].Value;
                if (int.TryParse(cnt, out var nv)) n2 = nv; else if (NumberWords.TryGetValue(cnt, out var nw)) n2 = nw;
                string sfx = place.Groups[3].Value;
                string where = !place.Groups[3].Success ? "best" : sfx.Contains("water") ? "near_water" : sfx.Contains("away") ? "away_from_homes"
                    : Regex.IsMatch(sfx, "homes|houses|housing|people") ? "near_homes" : Regex.IsMatch(sfx, "industry|factories") ? "near_industry" : "near_cursor";
                plan.Steps.Add(Step("place", ("name", sing), ("count", n2.ToString()), ("where", where)));
                plan.Reply = "Placing " + (n2 > 1 ? n2 + " " : Regex.IsMatch(what, "^[aeiou]") ? "an " : "a ") + what + (where == "best" ? "" : where == "near_cursor" ? " near the cursor" : " " + sfx.Trim()) + ".";
                return plan;
            }
        }
        if (Regex.IsMatch(r, @"\bupgrade"))
        {
            plan.Steps.Add(Step("say", ("text", "The helper can't add building upgrades yet. Place other buildings by name, for example: build a hospital")));
            plan.Reply = "Not something I can do yet.";
            return plan;
        }
        // Deleting, fixing, going somewhere, speed and questions come first: "remove the water tower"
        // must not build one.
        var del = Regex.Match(r, @"\b(delete|remove|bulldoze|demolish|destroy|get rid of|tear down|knock down|dezone|unzone|un-zone|take away)\s+(.*)$");
        if (del.Success)
        {
            string what = del.Groups[2].Value.Trim().TrimEnd('.', '!');
            what = Regex.Replace(what, @"\b(and fix.*|and then.*)$", "").Trim();
            bool all = Regex.IsMatch(what, @"^(all|every|each)\b");
            bool here = Regex.IsMatch(what, @"\b(this|here|at the cursor|under the cursor|that)\b");
            what = Regex.Replace(what, @"^((all|of|every|each|the|my|this|that|these|those)\s+)+", "");
            what = Regex.Replace(what, @"\s*(here|at the cursor|under the cursor)$", "").Trim();
            bool dezone = Regex.IsMatch(del.Groups[1].Value, "zone") || Regex.IsMatch(what, @"\bzon(e|ed|es|ing)\b");
            if (dezone)
            {
                // "dezone the industry", "remove all office zoning", "remove the zoning along Oak Street".
                var km = Regex.Match(what, @"\b(residential|homes?|houses?|housing|commercial|shops?|stores?|industrial|industry|factory|factories|offices?)\b");
                string street = Regex.Replace(what, @"\b(zon(e|ed|es|ing)|residential|homes?|houses?|housing|commercial|shops?|stores?|industrial|industry|factory|factories|offices?|all|the|in|of|city|whole|entire|everywhere|on|along|from|off)\b", " ");
                street = Regex.Replace(street, @"\s+", " ").Trim();
                if (km.Success) plan.Steps.Add(Step("dezone", ("kind", km.Value), ("where", here ? "cursor" : street != "" ? "street" : "everywhere"), ("name", street)));
                else plan.Steps.Add(Step("dezone", ("where", here || street == "" && !all ? "cursor" : "street"), ("name", street)));
                said.Add("taking off " + (km.Success ? km.Value + " " : "") + "zoning" + (street != "" ? " along " + street : km.Success && !here ? " in the whole city" : " at the cursor"));
                plan.Reply = Cap(string.Join(", ", said)) + ".";
                return plan;
            }
            else if (Regex.IsMatch(what, @"\b(abandon|ruin|destroyed|burned)")) plan.Steps.Add(Step("clear_abandoned"));
            else plan.Steps.Add(Step("delete", ("name", here || what == "it" ? "" : Singular(what)), ("where", here ? "cursor" : all ? "everywhere" : "nearest"), ("count", all ? "0" : "1")));
            said.Add("deleting " + (what.Length > 0 && !here ? what : "what is at the cursor"));
        }
        if (Has(r, " fix", "sort out", "problem", "issue", "what's wrong", "whats wrong")) { plan.Steps.Add(Step("fix_issues")); said.Add("fixing the city's problems"); }
        var go = Regex.Match(r, @"\b(go to|take me to|find|where is|where's|jump to)\s+(the\s+|my\s+)?(.*)$");
        if (go.Success && !del.Success) { plan.Steps.Add(Step("go_to", ("name", go.Groups[3].Value.Trim().TrimEnd('?', '.')))); said.Add("finding " + go.Groups[3].Value.Trim().TrimEnd('?', '.')); }
        if (Has(r, "unpause", "resume", "un-pause") || Regex.IsMatch(r, @"\b(play|continue|start) (the )?(game|time)\b")) { plan.Steps.Add(Step("speed", ("count", "1"))); said.Add("playing at speed 1"); }
        else if (Has(r, "pause", "stop time", "stop the time", "freeze")) { plan.Steps.Add(Step("speed", ("count", "0"))); said.Add("pausing"); }
        else if (Has(r, "fast", "speed up", "faster")) { plan.Steps.Add(Step("speed", ("count", "3"))); said.Add("speed 3"); }
        else if (Has(r, "normal speed", "slow down")) { plan.Steps.Add(Step("speed", ("count", "1"))); said.Add("speed 1"); }
        if (Regex.IsMatch(r, @"\b(how|what|status|overview|population|money)\b.*\?|\bhow (is|are|many|much)\b|\bstatus\b|\boverview\b") && plan.Steps.Count == 0)
        { plan.Steps.Add(Step("say", ("text", "@overview"))); said.Add("the city overview"); }
        if (del.Success || go.Success && plan.Steps.Count > 0 || plan.Steps.Exists(s => s["action"] == "say" || s["action"] == "speed" || s["action"] == "fix_issues"))
        {
            plan.Reply = said.Count == 0 ? "OK." : Cap(string.Join(", ", said)) + ".";
            return plan;
        }
        // A greener city: parks near the homes.
        if (Regex.IsMatch(r, @"\b(greener|green|nature|more parks|some parks|parks|trees|prettier|nicer|happier|happy)\b") && !Regex.IsMatch(r, @"\b(grid|zone|zones|zoning)\b"))
        {
            plan.Steps.Add(Step("place", ("name", "park"), ("count", "2"), ("where", "near_homes")));
            plan.Reply = "Placing 2 parks near the homes.";
            return plan;
        }
        bool grid = Regex.IsMatch(r, @"\b(grid|city|town|neighbou?rhood|district|new streets|new roads)\b") && Regex.IsMatch(r, @"\b(build|make|create|lay|add|give)\b")
            && !Regex.IsMatch(r, @"\b(on|along|beside) the (new|newest|latest|last) (streets|roads|grid)\b");
        // "near the homes" says where, not what: no zoning of homes for "a school near the homes".
        string placeWords = Regex.Match(r, @"\b(near|by|next to|beside|close to|away from)\s+(the\s+)?(homes|houses|housing|industry|factories|shops|offices)\b").Value;
        if (placeWords.Length > 0) r = r.Replace(placeWords, " ");
        string near = Has(r, "water", "shore", "lake", "river", "sea ", "coast", "beach") ? "water" : Has(r, "cursor", " here") ? "cursor" : "homes";
        if (grid)
        {
            int w = 3, d = 2;
            if (Has(r, "big", "large", "huge")) { w = 5; d = 4; }
            else if (Has(r, "medium")) { w = 4; d = 3; }
            var m = Regex.Match(r, @"(\d+)\s*(by|x)\s*(\d+)");
            if (m.Success) { w = Clamp(int.Parse(m.Groups[1].Value), 1, 6); d = Clamp(int.Parse(m.Groups[3].Value), 1, 6); }
            plan.Steps.Add(Step("build_grid", ("wide", w.ToString()), ("deep", d.ToString()), ("size", "112"), ("near", near)));
            said.Add("a " + w + " by " + d + " grid of streets" + (near == "water" ? " near the water" : ""));
        }
        void Zone(string kind, string[] words, string name)
        {
            foreach (var wd in words)
            {
                if (!r.Contains(wd)) continue;
                var m = Regex.Match(r, @"\b(\d+|a couple of|a few|several|one|two|three|four|five|six|seven|eight|nine|ten|an|a)\s+(\w+\s+){0,4}" + wd);
                int n = 2;
                if (m.Success) n = int.TryParse(m.Groups[1].Value, out var v) ? v : NumberWords.TryGetValue(m.Groups[1].Value, out var v2) ? v2 : 2;
                string dens = Has(r, "high density", "dense", "tower") ? "high" : Has(r, "medium density") ? "medium" : "low";
                // Along a street by name: "shops along Valley Street".
                var st = Regex.Match(r, @"\b(?:along|on|beside|by)\s+(?:the\s+)?([a-z][a-z' ]*?\s(?:street|road|avenue|lane|drive|way|boulevard|place|court|row|parkway))\b");
                if (st.Success && !grid)
                {
                    string stName = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(st.Groups[1].Value.Trim());
                    plan.Steps.Add(Step("zone", ("kind", kind), ("density", dens), ("count", Clamp(n, 1, 12).ToString()), ("where", "street"), ("name", stName)));
                    said.Add(n + (n == 1 ? " block of " : " blocks of ") + name + " along " + stName);
                    return;
                }
                bool newStreets = grid || Regex.IsMatch(r, @"\b(new|newest|latest|last) (streets|roads|grid)\b");
                plan.Steps.Add(Step("zone", ("kind", kind), ("density", dens), ("count", Clamp(n, 1, 12).ToString()), ("where", newStreets ? "new_streets" : near == "water" ? "near_water" : near == "cursor" ? "near_cursor" : "best")));
                said.Add(n + (n == 1 ? " block of " : " blocks of ") + name);
                return;
            }
        }
        Zone("homes", new[] { "hous", "home", "resident" }, "homes");
        Zone("shops", new[] { "shop", "commerc", "store" }, "shops");
        Zone("industry", new[] { "industr", "factor" }, "industry");
        Zone("offices", new[] { "office" }, "offices");
        // Jobs: industry and shops employ the most people early on.
        if (!plan.Steps.Exists(s => s["action"] == "zone") && Regex.IsMatch(r, @"\b(jobs?|work|workplaces?|employment|unemploy\w*)\b"))
        {
            plan.Steps.Add(Step("zone", ("kind", "industry"), ("density", "low"), ("count", "2"), ("where", "best")));
            plan.Steps.Add(Step("zone", ("kind", "shops"), ("density", "low"), ("count", "1"), ("where", "best")));
            said.Add("2 blocks of industry and 1 of shops, for jobs");
        }
        // Homes for people who want to move in.
        if (!plan.Steps.Exists(s => s["action"] == "zone") && Regex.IsMatch(r, @"\b(homeless|more people|population|grow|bigger)\b"))
        {
            plan.Steps.Add(Step("zone", ("kind", "homes"), ("density", "low"), ("count", "3"), ("where", "best")));
            said.Add("3 blocks of homes");
        }
        void Build(string system, params string[] words)
        {
            foreach (var wd in words)
            {
                if (!r.Contains(wd)) continue;
                var m = Regex.Match(r, @"\b(\d+|two|three|four|five|a couple of|a few|several)\s+(\w+\s+){0,1}" + Regex.Escape(wd));
                int n = 1;
                if (m.Success) n = int.TryParse(m.Groups[1].Value, out var v) ? v : NumberWords.TryGetValue(m.Groups[1].Value, out var v2) ? v2 : 1;
                n = Clamp(n, 1, 5);
                plan.Steps.Add(Step("build", ("system", system), ("count", n.ToString())));
                said.Add(n > 1 ? n + " " + system : system);
                return;
            }
        }
        Build("electricity", "power", "electric");
        Build("water", "water pump", "water tower", "drinking water", "no water", "more water", "need water", "water supply", "thirsty");
        Build("sewage", "sewage", "sewer");
        Build("garbage", "garbage", "landfill", "trash", "rubbish");
        Build("healthcare", "clinic", "hospital", "health", "sick", " ill ", "illness", "disease", "doctor");
        Build("deathcare", "cemetery", "deathcare", "crematorium", " dead ", "bodies", "corpse");
        Build("fire", "fire station", "fire house", "firehouse", "fires", "burning", "on fire");
        Build("police", "police", "crime", "criminal", "robber", "safety", "unsafe");
        Build("education", "school", "education");
        if (Has(r, "missing", "everything it needs", "utilities", "services") || plan.Steps.Exists(s => s["action"] == "zone") && General(request))
        { plan.Steps.Add(Step("build_missing")); said.Add("whatever is missing"); }
        if (Has(r, "connect", "join")) { plan.Steps.Add(Step("connect_all")); said.Add("the connections"); }
        if (Has(r, "abandon", "ruin", "clear")) { plan.Steps.Add(Step("clear_abandoned")); said.Add("clearing ruins"); }
        if (Has(r, "raise tax", "higher tax", "increase tax")) { plan.Steps.Add(Step("taxes", ("change", "1"))); said.Add("taxes up"); }
        if (Has(r, "lower tax", "reduce tax", "cut tax")) { plan.Steps.Add(Step("taxes", ("change", "-1"))); said.Add("taxes down"); }
        if (Has(r, "buy land", "buy tile", "map tile", "more land")) { plan.Steps.Add(Step("buy_land", ("count", "1"))); said.Add("a map tile"); }
        plan.Reply = said.Count == 0 ? "I did not understand that. Try words like grid, homes, shops, industry, power, water, school, or near the water." : "Doing this: " + string.Join(", ", said) + ".";
        return plan;
    }

    static string Singular(string w) => Regex.Replace(w, @"(ies)$", "y").Length < w.Length ? Regex.Replace(w, @"ies$", "y") : (w.EndsWith("s") && !w.EndsWith("ss") ? w.Substring(0, w.Length - 1) : w);

    static bool Has(string r, params string[] words) { foreach (var w in words) if (r.Contains(w)) return true; return false; }
    static int Clamp(int v, int lo, int hi) => Math.Max(lo, Math.Min(hi, v));

    static Dictionary<string, string> Step(string action, params (string k, string v)[] fields)
    {
        var d = new Dictionary<string, string> { ["action"] = action };
        foreach (var f in fields) d[f.k] = f.v;
        return d;
    }

    static string Clean(string s) => s.Replace("|", "/").Replace("\r", " ").Replace("\n", " ").Trim();

    static void Write(Plan plan, string prefix)
    {
        Console.WriteLine("REPLY|" + Clean(prefix + plan.Reply));
        foreach (var s in plan.Steps)
        {
            var sb = new StringBuilder("STEP");
            foreach (var kv in s)
            {
                if (kv.Value == "" || (kv.Value == "0" && kv.Key != "change" && !(kv.Key == "count" && (s["action"] == "speed" || s["action"] == "delete"))) || (kv.Value == "false" && kv.Key != "on")) continue;
                sb.Append('|').Append(kv.Key).Append('=').Append(Clean(kv.Value));
            }
            Console.WriteLine(sb.ToString());
        }
    }
}
