# Third-party notices

Concord (GPL-3.0-or-later) ships these libraries in its release. Their licenses follow.

| Library | Version | License | Project |
|---|---|---|---|
| K4os.Compression.LZ4, K4os.Compression.LZ4.Streams | 1.3.8 | MIT | https://github.com/MiloszKrajewski/K4os.Compression.LZ4 |
| K4os.Hash.xxHash | 1.0.8 | MIT | https://github.com/MiloszKrajewski/K4os.Hash.xxHash |
| SharpCompress (unpacking a dropped tool's 7z / rar: `concord tools install`) | 0.50.12 | MIT | https://github.com/adamhathcock/sharpcompress |
| Tomlyn | 0.17.0 | BSD-2-Clause | https://github.com/xoofx/Tomlyn |
| YamlDotNet | 16.3.0 | MIT | https://github.com/aaubry/YamlDotNet |

The download also holds Microsoft's .NET 10 runtime for win-x64, unchanged (Microsoft.NETCore.App and
Microsoft.WindowsDesktop.App; `ConcordDesktop.deps.json` names the exact version), https://github.com/dotnet/runtime. The runtime's own
list of its files, `Microsoft.NETCore.App.deps.json`, comes from the same package, so that Concord can start houseCARL with this .NET. Its
licence and its own third-party notices are in `licenses\dotnet\`.

## Concord Desktop (ConcordDesktop.exe)

The optional window, ConcordDesktop.exe in the same download as concord.exe (GPL-3.0-or-later, like Concord). Besides Concord's own files it ships:

| Library | Version | License | Project |
|---|---|---|---|
| Microsoft Edge WebView2 SDK (Microsoft.Web.WebView2: Core, WinForms, WebView2Loader.dll) | 1.0.4402.50 | BSD-3-Clause | https://www.nuget.org/packages/Microsoft.Web.WebView2 |

The WebView2 Runtime itself is part of Windows (Windows 11) or Microsoft's own download; it is not shipped.

## SkySteward (ported source, GPL-3.0-only)

Author: A Piranha (Piranha91). Source: https://github.com/Piranha91/SkySteward, commit c27cf8c4 (20 Dec 2026).
Ported with the author's permission; A Piranha is co-author of these parts. Each ported file names its original path.
- From SkySteward, Nexus page catalogue: src/SkySteward.Nexus/NexusCatalog.cs, NexusCatalogContents.cs,
  NexusCatalogModels.cs, NexusFileSearch.cs -> src/Concord.Core/Steward/Catalog/ (same names); src/nexuscatalog/CatalogCommands.cs,
  CatalogRender.cs -> src/Concord.Core/Steward/Catalog/ (same names); tests/SkySteward.Tests/NexusCatalogGuard.cs,
  NexusContentsFixtures.cs and the catalogue's tests -> tests/Concord.Tests/StewardCatalog*.cs.
- From SkySteward, patch search: skysteward/patchsearch.py -> src/Concord.Core/Steward/PatchSearch/PatchSearch.cs;
  skysteward/records.py (the patch-candidates record) -> PatchCandidates.cs; tests/python/test_patchsearch.py,
  test_records.py (patch-candidates) -> tests/Concord.Tests/StewardPatchSearchTests.cs; docs/PATCH-DISCOVERY.md and
  INSTANCE-RECORDS.md (patch-candidates) -> docs/steward/PATCH-SEARCH.md.
- From SkySteward, WHAM adapter: skysteward/wham.py (with wham_program from skysteward/toolpaths.py) ->
  src/Concord.Core/Steward/Wham/Wham.cs (its read_discovery also -> PatchSearch/WhamDiscoveryRecord.cs);
  tests/python/test_wham.py -> tests/Concord.Tests/StewardWhamTests.cs; docs/WHAM.md -> docs/steward/WHAM.md.
- From SkySteward, installation history ("Concord Capture"):
  mo2plugin/skysteward_capture/{__init__,bridge,controller,dialogwatch,window}.py -> companion-mo2/concord/concord_capture/;
  skysteward/{__init__,capture,installations,ricimport,records}.py -> companion-mo2/concord/concord_capture/engine/skysteward/
  (vendored, pinned; capture.py without its Nexus page fetch); tests/python/{fixtures,test_capture,test_installations,
  test_ricimport,test_records}.py -> companion-mo2/tests/; scripts/check_mo2_plugin.py -> companion-mo2/scripts/;
  skysteward/capture.py + records.py (reader parts) -> src/Concord.Core/Steward/Installs/InstallLedger.cs;
  skysteward/ricimport.py -> src/Concord.Core/Steward/Installs/RicImport.cs; their tests -> tests/Concord.Tests/StewardInstalls*.cs.
- From SkySteward, patch age: skysteward/patchage.py, patchreview.py, baseline.py and tests/python/test_patchage.py ->
  src/Concord.Core/Steward/PatchAge/PatchAge.cs, PatchReview.cs, Baseline.cs, tests/Concord.Tests/StewardPatchAgeTests.cs;
  the require / read_file / write_new helpers of ricimport.py and file_digest of installations.py -> AgeSupport.cs.
  Not ported: baseline.py's download with a personal Nexus API key (Concord names the exact file instead).
- From SkySteward, patch tracking: skysteward/patchstate.py, patchcapture.py, patchdiff.py, patchorder.py, patchtrack.py ->
  src/Concord.Core/Steward/PatchTrack/PatchState.cs, PatchCapture.cs, PatchDiff.cs, PatchOrder.cs, PatchTrack.cs;
  the helpers they call from ricimport.py, records.py (decisions, patch-tracking), patchreview.py and patchage.py
  (read_facts, folder_history) -> TrackJson.cs, TrackRecords.cs, TrackFacts.cs (one copy, which patch age uses too);
  tests/python/test_patchtrack.py -> tests/Concord.Tests/StewardPatchTrackTests.cs; docs/PATCH-TRACKING.md ->
  docs/steward/PATCH-TRACKING.md.
- From SkyWright (via SkySteward), https://github.com/Piranha91/SkyWright:
  skysteward/modnames.py and its tests -> src/Concord.Core/Steward/Catalog/ModNames.cs, tests/Concord.Tests/StewardModNamesTests.cs,
  and its offline reads -> companion-mo2/concord/concord_capture/engine/skysteward/modnames.py;
  patch finding: src/patchfind/Program.cs -> src/Concord.Core/Steward/PatchFind/PatchFindRun.cs; src/patchfind/PatchIndex.cs ->
  PatchIndex.cs; src/patchfind/DiscoveryHits.cs -> DiscoveryHits.cs; src/poolprobe/Program.cs -> PoolProbe.cs;
  src/fomodprobe/Program.cs -> FomodProbe.cs; src/fomodprobe/FomodModel.cs -> FomodModel.cs; the 7-Zip helpers of poolprobe
  and fomodprobe -> SevenZip.cs; tests/python/test_patchfind.py, test_discovery_archives.py, fixtures.py and
  tests/SkySteward.Tests/FomodProof*.cs -> tests/Concord.Tests/StewardPatchFindTests.cs, StewardDiscoveryArchivesTests.cs,
  StewardFomodProofTests.cs; docs/PATCH-DISCOVERY.md -> docs/steward/PATCH-DISCOVERY.md;
  skysteward/patchsearch.py (SkySteward took it from SkyWright's integration/housecarl);
  author reading: src/pagetext/PageWords.cs, RawPageArchive.cs, Program.cs, src/SkySteward.Mo2/ProfileFacts.cs (+ the filename
  map and header reader of ProfilePlugins.cs), skysteward/authorreading.py -> src/Concord.Core/Steward/AuthorReading/PageWords.cs,
  RawPageArchive.cs, PageText.cs, ProfileFacts.cs, Verify.cs; docs/AUTHOR-READING.md and claude-plugin/skills/author-reading
  (SKILL.md, evals/reading-cases.json) -> plugin/skills/concord-mod-research/author-reading.md, its Author advice section and
  evals/author-reading-cases.json; tests/python/test_authorreading.py, test_pagetext.py, test_page_archive.py and
  FetchThenPrepareTests.cs -> tests/Concord.Tests/StewardAuthorReadingTests.cs, StewardPageTextTests.cs, StewardPageArchiveTests.cs;
  current_facts of authorreading.py -> PatchTrack/TrackFacts.cs and plugin_folders of modnames.py -> PatchAge/AgeSupport.cs.
- Adapted from HappyCRappy (via SkySteward), https://github.com/Synthesis-Collective/HappyCRappy at fe6b18d4, by the
  same author, reused with permission: the snapshot, stash and review models behind patchstate.py, patchcapture.py,
  patchdiff.py, patchorder.py and patchtrack.py, so Concord's PatchState.cs, PatchCapture.cs, PatchDiff.cs, PatchOrder.cs,
  PatchTrack.cs and their tests. No HappyCRappy code or binary is included; its snapshot and LoadOrderStash files are read
  as data.
Not taken: SkySteward's files derived from houseCARL (its HTTP source NexusSource.cs, AtomicFile.cs, ModRef.Parse and the
MO2 readers Mo2Instance, Mo2LoadOrder, Mo2ModMeta); Concord uses its own (Steward/Catalog/LiveSource.cs, Util/AtomicFile.cs,
CatalogSupport.cs, Mo2/). Patch finding reads plugin headers with Concord's Formats/Esp.cs instead of ProfilePlugins.cs. Concord's own additions
beside the ported files (not SkySteward's): LocalReview.cs (patch age's first reader, Concord's Formats/PluginDiff),
LedgerHistory.cs (patch age over Concord's installation ledger) and TrackFacts.Build.
Interoperability only (nothing copied): 7-Zip by Igor Pavlov (LGPL-2.1 + unRAR restriction), run as a separate,
user-installed program (patch finding and patch age); WHAM nexus-api-tool's program, which `concord patches wham
--use-wham-exe` can still run for a comparison (installed by the user, not bundled; its method is ported, see "WHAM
nexus-api-tool" below); Remember Installation Choices by
miere (https://www.nexusmods.com/skyrimspecialedition/mods/140678), whose save format RicImport and Concord Capture read.
Concord Capture runs inside Mod Organizer 2 on MO2's own Python, mobase and PyQt6, which MO2 supplies; none is bundled.

## WHAM nexus-api-tool (ported: the two Nexus lookups)

Author: Cecell. Source: https://github.com/cecell/wham-nexus-api-tool, src/main.cpp at commit
68459fb5465738b871689bd38db5826f5a4b27f9 (22 Dec 2026). License: GPL-3.0 (Concord is GPL-3.0-only).
- search-files (cmd_search_files: the modFileContents query with the fileNameWildcard filter, the mod-id range split
  in halves above 10,000 results, pages of 80) and dependents (requirement_nodes and cmd_dependents:
  legacyModsByDomain's modRequirements.modsRequiringThisMod, 50 a request), with WHAM's query pace of one request per
  3 seconds -> src/Concord.Core/Steward/Wham/NexusLookup.cs (C#; through Concord's keyless POST and Internet switch).
  Tests: tests/Concord.Tests/NexusLookupTests.cs on Nexus answers recorded by Concord (Fixtures/nexus-lookup).

## xEdit script ports (methods, no code)

`concord xfix` re-implements what these xEdit scripts do on Concord's own plugin reader (src/Concord.Core/Xfix,
src/Concord.Core/Formats/EspRecords.cs, NifTextures.cs). No script file is shipped and no line of script code is copied:
the checks, settings and output columns follow the scripts' descriptions and behaviour.
- nicktheduke, Sloppy xEdit Utility Package, https://www.nexusmods.com/skyrimspecialedition/mods/197466 (Missing Assets,
  Stacked Duplicates, Clean Invalid Keywords, NPC Gear Duplicates 1.0, Relevel Gear 1.0), used as its page allows, with credit. The page
  says: "Use, edit and include these in your own tools and lists. Credit appreciated. Please don't reupload the pack
  as-is." The page credits ElminsterAU and the xEdit team, and UESP for the material tables.
- robertgk2017, Rob's Bug Fixes - Our xEdit Scripts, https://www.nexusmods.com/skyrimspecialedition/mods/66652 (z-range
  scripts 2.0), research with Kojak; the page credits xEdit's Jonathan Ostrus and Zilav for help with the scripts.
  Concord applies the rule from the page (objects and navmesh vertices outside z +-30,000; objects set to -30,000);
  none of the script code.
- xEdit (SSEEdit) by ElminsterAU and the xEdit team, https://github.com/TES5Edit/TES5Edit (MPL-2.0): the scripts run on
  it; its concepts (winning override, referenced-by) are mirrored, its code is not used.

## Record clashes (ideas and a file format, no code)

Record clashes was inspired by Mutagen Conflict Check by ProxyTwisted. Conflict ideas and the ModGroups file format come
from xEdit by ElminsterAU and the xEdit team.
- ProxyTwisted, Mutagen Conflict Check, https://www.nexusmods.com/skyrimspecialedition/mods/204453 (GPL-3.0). No code is
  taken and the program is not shipped. Concord does not use Mutagen to read or write plugins here; it uses its own reader.
- xEdit (SSEEdit) by ElminsterAU and the xEdit team, https://github.com/TES5Edit/TES5Edit (MPL-2.0). Concord reads
  `.modgroups` files, a format made for xEdit, and mirrors its idea of losing and winning records. No code is taken.

## Concord Companion (ConcordCompanion.dll)

The Companion SKSE plugin is a separate archive, built statically (vcpkg triplet x64-windows-static) from `companion\`
in Concord's source with these libraries. The whole DLL is under GPL-3.0 (CommonLibSSE NG and MCM Bridge's header are
GPL-3.0); its corresponding source is Concord's repository at the release tag plus the library versions below
(`companion\vcpkg.json` pins the vcpkg baseline).

| Library | Version | License | Project |
|---|---|---|---|
| CommonLibSSE NG (alandtse CommonLibVR, ng branch) | commit 8ffc2b7 | GPL-3.0 | https://github.com/alandtse/CommonLibVR |
| MCM Bridge host API header (MCMBridgeHost.h) | 1.1.0, commit c039e67 | GPL-3.0 | https://github.com/Wuerfelhusten/MCM-Bridge |
| spdlog | 1.17.0 | MIT | https://github.com/gabime/spdlog |
| {fmt} | 12.2.0 | MIT | https://github.com/fmtlib/fmt |
| nlohmann/json | 3.12.0 | MIT | https://github.com/nlohmann/json |
| DirectXTK | 2026-05-07 | MIT | https://github.com/microsoft/DirectXTK |
| DirectXMath | 2026-06-12 | MIT | https://github.com/microsoft/DirectXMath |
| rapidcsv | 9.07 | BSD-3-Clause | https://github.com/d99kris/rapidcsv |
| Xbyak | 7.28 | BSD-3-Clause | https://github.com/herumi/xbyak |

The GPL-3.0 text is `LICENSE`. The other licenses follow.

## Concord (concord.exe) - library licenses

## K4os.Compression.LZ4, K4os.Compression.LZ4.Streams, K4os.Hash.xxHash - MIT

Copyright (c) 2017 Milosz Krajewski

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## SharpCompress - MIT

Copyright (c) 2025 Adam Hathcock

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## Tomlyn - BSD-2-Clause

Copyright (c) Alexandre Mutel. All rights reserved.

Redistribution and use in source and binary forms, with or without modification, are permitted provided that the
following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following
   disclaimer.
2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following
   disclaimer in the documentation and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES,
INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY,
WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## YamlDotNet - MIT

Copyright (c) Antoine Aubry and contributors

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## spdlog (Companion) - MIT

The MIT License (MIT)

Copyright (c) 2016 - present, Gabi Melman and spdlog contributors.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.  IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.

-- NOTE: Third party dependency used by this software --
This software depends on the fmt lib (MIT License),
and users must comply to its license: https://raw.githubusercontent.com/fmtlib/fmt/master/LICENSE

## {fmt} (Companion) - MIT

Copyright (c) 2012 - present, Victor Zverovich and {fmt} contributors

Permission is hereby granted, free of charge, to any person obtaining
a copy of this software and associated documentation files (the
"Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish,
distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject to
the following conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE
LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION
WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## nlohmann/json (Companion) - MIT

MIT License 

Copyright (c) 2013-2025 Niels Lohmann

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## DirectXTK (Companion) - MIT

MIT License

Copyright (c) Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE

## DirectXMath (Companion) - MIT

MIT License

Copyright (c) Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE

## rapidcsv (Companion) - BSD-3-Clause

BSD 3-Clause License

Copyright (c) 2017, Kristofer Berggren
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.

* Neither the name of the copyright holder nor the names of its
  contributors may be used to endorse or promote products derived from
  this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## Xbyak (Companion) - BSD-3-Clause

Copyright (c) 2007 MITSUNARI Shigeo
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

Redistributions of source code must retain the above copyright notice, this
list of conditions and the following disclaimer.
Redistributions in binary form must reproduce the above copyright notice,
this list of conditions and the following disclaimer in the documentation
and/or other materials provided with the distribution.
Neither the name of the copyright owner nor the names of its contributors may
be used to endorse or promote products derived from this software without
specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE
LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF
THE POSSIBILITY OF SUCH DAMAGE.

## Microsoft Edge WebView2 SDK (Concord Desktop) - BSD-3-Clause

Copyright (C) Microsoft Corporation. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

   * Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.
   * Redistributions in binary form must reproduce the above
copyright notice, this list of conditions and the following disclaimer
in the documentation and/or other materials provided with the
distribution.
   * The name of Microsoft Corporation, or the names of its contributors 
may not be used to endorse or promote products derived from this
software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

The package's own NOTICE.txt:

```
NOTICES AND INFORMATION
Do Not Translate or Localize

This software incorporates material from third parties. Microsoft makes certain
open source code available at https://3rdpartysource.microsoft.com, or you may
send a check or money order for US $5.00, including the product name, the open
source component name, and version number, to:

Source Code Compliance Team
Microsoft Corporation
One Microsoft Way
Redmond, WA 98052
USA

Notwithstanding any other terms, you may reverse engineer this software to the
extent required to debug changes to any libraries licensed under the GNU Lesser
General Public License.

----------------------------------------------------------------

Antlr3.Runtime 3.5.2-rc1 - BSD 3-Clause

[The "BSD license"]
Copyright (c) 2011 The ANTLR Project
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

 1. Redistributions of source code must retain the above copyright
    notice, this list of conditions and the following disclaimer.
 2. Redistributions in binary form must reproduce the above copyright
    notice, this list of conditions and the following disclaimer in the
    documentation and/or other materials provided with the distribution.
 3. Neither the name of the copyright holder nor the names of its
    contributors may be used to endorse or promote products derived from
    this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE AUTHOR ``AS IS'' AND ANY EXPRESS OR
IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES
OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED.
IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT
NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF
THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

---------------------------------------------------------

---------------------------------------------------------

StringTemplate4 4.0.9-rc1 - BSD 3-Clause

[The "BSD license"]
Copyright (c) 2011 The ANTLR Project
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

 1. Redistributions of source code must retain the above copyright
    notice, this list of conditions and the following disclaimer.
 2. Redistributions in binary form must reproduce the above copyright
    notice, this list of conditions and the following disclaimer in the
    documentation and/or other materials provided with the distribution.
 3. Neither the name of the copyright holder nor the names of its
    contributors may be used to endorse or promote products derived from
    this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE AUTHOR ``AS IS'' AND ANY EXPRESS OR
IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES
OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED.
IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT
NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF
THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

---------------------------------------------------------
```
