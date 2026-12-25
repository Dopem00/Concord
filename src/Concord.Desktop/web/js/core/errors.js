// Errors in plain words (DESIGN 4.7): Concord's exit code + first error line -> what happened, what it means for you,
// the one thing to do. The raw line always stays one click away (Technical detail, Copy details). First match wins.
window.Concord = window.Concord || {};
(function (C) {
  // exit codes as M16 documents them; until M16 a lock timeout is exit 1 and is matched on its message
  const EXIT = { ok: 0, failed: 1, warnings: 2, busy: 3, stopped: 130 };

  const RULES = [
    { id: "stopped", test: (e) => e.exit_code === EXIT.stopped || e.state === "stopped" || e.outcome === "stopped" || e.outcome === "killed",
      title: "You stopped this check",
      body: (e) => `Finished steps keep their results.${e.skipped ? ` ${e.skipped} ${e.skipped === 1 ? "step" : "steps"} did not run.` : ""}`,
      actions: ["run-rest", "copy"] },
    // quick win 5: concord.exe never reached its own code (a .NET host status code) or Windows would not start it
    { id: "dotnet", test: (e) => e.error_key === "dotnet",
      title: "Concord could not start .NET",
      body: () => `The .NET files in Concord's folder are missing or damaged. Unzip the whole Concord download into its folder again, then try again. (Only if you built Concord yourself: ${C.util.ext(dotnetPage(10), "get .NET 10 from Microsoft")}.) Nothing was changed.`,
      html: true, actions: ["retry", "copy"] },
    { id: "start-failed", test: (e) => e.error_key === "start-failed" || e.code === "start-failed",
      title: "Windows did not start concord.exe",
      body: (e) => `${/virus|blocked|policy|denied/i.test(e.first_line) ? "Windows or an antivirus blocked it. Allow concord.exe there (or unzip Concord again if it was removed), then try again." : "Is concord.exe still in Concord's folder? Unzip the whole Concord download into one folder again, then try again."} Nothing was changed.`,
      actions: ["retry", "copy"] },
    { id: "busy", test: (e) => e.exit_code === EXIT.busy || e.outcome === "busy" || e.error_key === "busy" || /another Concord command has been writing this workspace|\.write\.lock/.test(e.first_line),
      title: "Another Concord was working on this list",
      body: () => "A command line or Claude Code session was writing Concord's notes for this profile the whole time this check waited, so this check did not run. Nothing is lost. Try again when the other one has finished.",
      actions: ["retry", "copy"] },
    { id: "no-instance", test: (e) => e.error_key === "no-instance" || /--instance DIR is required/.test(e.first_line),
      title: "Concord could not find your Mod Organizer",
      body: () => "Pick its folder: the one with ModOrganizer.ini in it.",
      actions: ["settings"] },
    { id: "no-workspace", test: (e) => e.error_key === "no-workspace" || e.code === "no-workspace" || /no workspace\.json in/.test(e.first_line),
      title: "Concord has no notes for this list yet",
      body: () => "Pick your Mod Organizer and profile again: the window then makes the notes folder for it.",
      actions: ["settings"] },
    { id: "profile-gone", test: (e) => e.error_key === "profile-gone" || /profile '([^']*)' (is not|not found|does not exist)/i.test(e.first_line),
      title: "This profile is not in Mod Organizer any more",
      body: (e) => `The profile '${(e.first_line.match(/profile '([^']*)'/) || [])[1] || ""}' is not in this MO2 any more. Pick another one.`,
      actions: ["settings"] },
    { id: "mo2-profile", test: (e) => e.error_key === "profile-not-selected" || /houseCARL reads the profile MO2 has selected/.test(e.first_line),
      title: "MO2 has another profile selected",
      body: (e) => {
        const none = (e.first_line.match(/none selected yet.*select '([^']*)'/) || [])[1];
        if (none) return `Mod Organizer has no profile selected yet. Open it once, select <b>${C.util.esc(none)}</b>, close it and check again.`;
        const q = e.first_line.match(/'([^']*)'[^']*'([^']*)'/) || [];
        return `The plugin check reads the profile MO2 has open, and that is <b>${C.util.esc(q[1] || "another one")}</b>, not <b>${C.util.esc(q[2] || "this one")}</b>. Concord stopped before the plugin check so the results are not mixed up. Switch MO2 to ${C.util.esc(q[2] || "this profile")} and check again.`;
      },
      html: true, actions: ["retry", "copy"] },
    { id: "records-profile", test: (e) => /RecordsProblem|records (were )?made from another profile/i.test(e.first_line),
      title: "The plugin data is from another profile",
      body: () => "The plugin data was read while MO2 had another profile open. Switch MO2 to this list's profile and check again.",
      actions: ["retry", "copy"] },
    { id: "housecarl-instance", test: (e) => /houseCARL's load_order_status failed/.test(e.first_line) && /no Mod Organizer 2 instance configured/.test(e.first_line),
      title: "houseCARL does not know which Mod Organizer to read",
      body: () => "A newly downloaded houseCARL asks an AI app for its Mod Organizer folder the first time, and there is none here. This window tells houseCARL the folder of your list every time it starts it, so press Check again.",
      actions: ["retry", "copy"] },
    // no .NET on this PC (0x80008083): houseCARL's own exe never starts
    { id: "housecarl-dotnet", test: (e) => HOUSECARL_NET.test(e.first_line),
      title: "houseCARL needs .NET, and this PC does not have it",
      body: (e) => `Without it the plugin check cannot run. ${C.util.ext(dotnetPage(housecarlNet(e.first_line)), `Get the .NET ${housecarlNet(e.first_line)} Runtime from Microsoft`)} (.NET Runtime, x64), install it, then check again. Everything else in Concord works without it.`,
      html: true, actions: ["retry", "copy"] },
    { id: "housecarl-off", test: (e) => /houseCARL is switched off/.test(e.first_line),
      title: "houseCARL is switched off",
      body: () => `You chose Do not use houseCARL, and this step needs it. Everything else in Concord works without it. <a href="#settings">Settings</a> has the switch.`,
      html: true, actions: ["settings", "copy"] },
    { id: "housecarl-missing", test: (e) => e.error_key === "housecarl-missing" || HOUSECARL_MISSING.test(e.first_line),
      title: "This needs houseCARL",
      // recommended, not required (the user 21 Dec): one line with its download page, never a dead end
      body: () => `${needsHouseCarl()} Everything else in Concord works without it.`,
      html: true, actions: ["settings", "copy"] },
    // before "another Mod Organizer": its line begins the same when houseCARL was only slow, or had ended (firstday023 F18)
    { id: "housecarl-slow", test: (e) => e.error_key === "housecarl-slow" || /houseCARL (\S+ did not answer within|stopped working during) /.test(e.first_line),
      title: "houseCARL needed too long",
      body: () => "Concord waited for houseCARL's answer and then gave up. That happens with a big list, on a slow disk, or while the PC is busy. Nothing is wrong with your list, and the other checks work without houseCARL. With more time, Concord waits up to an hour.",
      actions: ["patient", "copy"] },
    { id: "housecarl-down", test: (e) => e.error_key === "housecarl-down" || /houseCARL (exited \(code|closed the connection|did not answer|not reachable|MCP)|housecarl-mcp.*(exited|timed out)/i.test(e.first_line),
      title: "houseCARL did not start, or ended early",
      body: () => "Press Try again. If it says the same, get the newest houseCARL, or switch it off in Settings: the other checks work without it.",
      actions: ["retry", "settings", "copy"] },
    { id: "housecarl-other", test: (e) => e.error_key === "housecarl-other-instance" || /houseCARL's load_order_status failed|houseCARL is bound to|another MO2 instance/i.test(e.first_line),
      title: "houseCARL is set to another Mod Organizer",
      body: () => "houseCARL is set to another MO2 setup than this list, so Concord did not trust its answers. Press Check again. If it says the same, get the newest houseCARL, or switch it off in Settings: the other checks work without it.",
      actions: ["retry", "copy"] },
    // houseCARL refused a question over one plugin it cannot read (Nexus 25 Dec: the page showed only the answer's heading)
    { id: "housecarl-plugin", test: (e) => !!unreadPlugin(e),
      title: "houseCARL cannot read one of your plugins",
      body: (e) => `houseCARL could not read <b>${C.util.esc(unreadPlugin(e))}</b> and stopped there. The game may still read it. Nothing was changed. Look for a newer version of its mod, or turn the plugin off if you do not need it, then press Try again. Technical detail has houseCARL's own words.`,
      html: true, actions: ["retry", "copy"] },
    // houseCARL's or Windows' words for "no internet" sat inside "This check stopped. houseCARL ... failed" (try021)
    { id: "no-internet", test: (e) => /couldn['’]t reach Nexus|need an internet connection|Nexus did not answer \(|No such host is known|\(api\.nexusmods\.com:443\)/i.test(e.first_line),
      title: "No connection to Nexus",
      body: () => "Nexus did not answer. Is this PC online, and does a firewall let Concord through? Nothing was changed, and the checks that only read this PC work without internet. Press Check again when you are online.",
      actions: ["retry", "copy"] },
    // a tool Concord could not get (ToolGet.cs), also when a virus scanner holds the file: no check stopped, and its own words say what to do (firstday023 F21)
    { id: "download", test: (e) => /Nothing was installed\. Get the zip|could not keep the download in its tools folder/.test(e.first_line),
      title: "The tool was not installed",
      body: (e) => C.util.esc(e.first_line),
      html: true, actions: ["retry", "copy"] },
    // any other refusal: houseCARL's reason, not the heading of its answer
    { id: "housecarl-refused", test: (e) => HOUSECARL_REFUSED.test(e.first_line),
      title: "houseCARL could not do its part",
      body: (e) => `houseCARL answered: "${C.util.esc(refusal(e))}" Nothing was changed, and the other checks work without houseCARL. Press Try again. If it says the same, press Copy details, look the text over (it can name folders on your PC) and post it on Concord's Nexus page.`,
      html: true, actions: ["retry", "copy"] },
    { id: "in-use", test: (e) => /in use by another process|being used by another process/i.test(e.first_line),
      title: "The game is still writing this save",
      body: () => "Nothing was changed. Close the game, then press Try again.",
      actions: ["retry", "copy"] },
    { id: "older-concord", test: (e) => e.error_key === "unknown-command" || /^(error: )?unknown command '/.test(e.first_line),
      title: "This Concord is older than the window",
      body: () => "It does not know this command yet. Update Concord's main files (the same Nexus page), then try again.",
      actions: ["copy"] },
    { id: "no-saves", test: (e) => e.error_key === "no-saves",
      title: "No saves yet",
      // the CLI's line names the folder ("no save (.ess) in <folder>"): said, with the game logs folder setting
      body: (e) => {
        const m = /\bin (.+?)\s*$/.exec(e.first_line || "");
        return `Concord found no save in ${m ? `<span class="mono">${C.util.esc(m[1])}</span>` : "this profile's saves folder"}. Play and save once, then check again.` +
          ` Are your saves somewhere else? <a href="#settings" data-part="logs-setting">Set the game logs folder in Settings</a> (Concord looks for the saves in the same My Games folder).`;
      },
      html: true, actions: ["retry", "copy"] },
    { id: "damaged", test: (e) => e.code === "damaged",
      title: "Concord's notes for this card are damaged",
      body: () => "The file this card reads could not be read. Nothing in your game or your mods is affected. Check again writes it new.",
      actions: ["retry", "copy"] },
    // MapContext.MissingMessage: a step that needs the list read (or the plugin records) before it (rctest1221)
    { id: "not-read", test: (e) => NOT_RUN.test(e.first_line),
      title: (e) => NOT_RUN.exec(e.first_line)[1] === "records" ? "This needs the full check first" : "Concord has not read this list yet",
      body: (e) => NOT_RUN.exec(e.first_line)[1] === "records"
        ? "The full check reads your plugins through houseCARL (recommended, not required). Nothing was changed. With houseCARL set up (Settings > Tools), press Check again on Home: it reads them first."
        : "This step works on Concord's reading of your list, and the list has not been read yet. Nothing was changed. Press Check again on Home: it reads the list first (a few minutes on a large list).",
      actions: ["copy"] },
    // one of the two Ask Nexus lookups with the Internet off and no saved answer to the question (B3): it needs the setting
    { id: "lookup-offline", test: (e) => e.error_key === "offline-no-answer" || /so Nexus was not asked, and no saved answer to this question/.test(e.first_line),
      title: "This lookup needs the Internet",
      body: () => 'Nexus was not asked, and Concord has no saved answer to this question. Set <a href="#settings">Settings &gt; Internet</a> to Ask me each time or Allow, then ask again.',
      html: true, actions: ["settings", "copy"] },
    // catalog add / refresh asked Nexus and stored nothing (review 22 Dec, S3): it is known how far it got
    { id: "nothing-saved", test: (e) => /^(error: )?nothing was saved: /.test(e.first_line),
      title: "Nothing was saved",
      body: (e) => `${e.first_line.replace(/^(error: )?nothing was saved: /, "")}. The pages saved before are still there.`,
      actions: ["retry", "copy"] },
    // the command refused what it was given (exit 2 with the key "refused" or a REFUSED line): not a check that stopped halfway
    { id: "refused", test: (e) => e.error_key === "refused" || /^(error: )?REFUSED: /.test(e.first_line),
      title: "Concord did not do this",
      body: (e) => C.util.esc(e.first_line.replace(/^(error: )?(REFUSED: )?/, "") || "It gave no reason."),
      html: true, actions: ["retry", "copy"] },
    { id: "other", test: () => true,
      title: "This check stopped",
      body: (e) => `${C.util.esc(e.first_line || "Concord ended without a message")}. Concord cannot tell how far it got; press Check again.`,
      html: true, actions: ["retry", "copy"] }
  ];

  // houseCARL is recommended, not required (the user 21 Dec): a part that needs it says so in one line with its page
  const HOUSECARL_PAGE = "https://www.nexusmods.com/skyrimspecialedition/mods/181738";
  const HOUSECARL_MISSING = /houseCARL( server)? not found/;
  // said by houseCARL's failed start, or by Concord before it starts it (DotNet.cs); the number is the .NET it needs
  const HOUSECARL_NET = /houseCARL needs the \.NET(?: (\d+))?|\.NET[^.]* Runtime (\d+) \(x64\) is missing\. houseCARL/;
  const housecarlNet = (line) => { const m = HOUSECARL_NET.exec(String(line || "")) || []; return m[1] || m[2] || "10"; };
  const dotnetPage = (v) => `https://dotnet.microsoft.com/download/dotnet/${v}.0`;
  const HOUSECARL_REFUSED = /^(?:error: )?houseCARL housecarl_\w+ failed: (.*)$/;
  // a run kept by 0.2.3 or older has the heading of houseCARL's answer as its line; the reason stands in the last lines
  const HEADING = /^[\w ]+?(?:\s+[\w.]+=\S+)+$/;
  function refusal(e) {
    const said = (HOUSECARL_REFUSED.exec(e.first_line) || [])[1] || "";
    const why = !HEADING.test(said) ? said : ((e.tail || []).find((l) => /^error: (?!houseCARL )/.test(l)) || "").replace(/^error: /, "") || "it gave no reason";
    return why.length > 300 ? why.slice(0, 300).replace(/\s+\S*$/, "") + " ..." : why;
  }
  // the plugin houseCARL left out because it cannot read it, when that is why it refused
  const unreadPlugin = (e) => (HOUSECARL_REFUSED.test(e.first_line) && /plugin '(.+?)' was excluded from this session/.exec(refusal(e)) || [])[1];
  const NOT_RUN = /'concord (\w+)' has not run in this workspace/;
  function needsHouseCarl() {
    return `This part needs houseCARL, which is recommended, not required: ${C.util.ext(HOUSECARL_PAGE, "get houseCARL")}.`;
  }
  // a refusal or error line as HTML: houseCARL not found becomes the one line with its page, anything else is escaped
  const lineHtml = (line) => HOUSECARL_MISSING.test(String(line || "")) ? needsHouseCarl().replace(/\.$/, "") : C.util.esc(line);

  // e: { exit_code, first_line, tail, state, code, skipped, step }
  function explain(e) {
    const x = Object.assign({ first_line: "", tail: [] }, e);
    x.first_line = String(x.first_line || x.message || "").replace(/^error:\s*/, "error: ");
    const rule = RULES.find((r) => r.test(x));
    const body = rule.body(x);
    const detail = [x.step ? `concord ${x.step}  exit ${x.exit_code ?? "?"}` : x.exit_code != null ? `exit ${x.exit_code}` : "", x.first_line || x.message, ...(x.tail || [])]
      .filter(Boolean).join("\n");
    return { id: rule.id, title: typeof rule.title === "function" ? rule.title(x) : rule.title, body, html: !!rule.html, actions: rule.actions, detail };
  }

  C.errors = { EXIT, RULES, explain, housecarlNet, HOUSECARL_PAGE, needsHouseCarl, lineHtml };
})(window.Concord);
