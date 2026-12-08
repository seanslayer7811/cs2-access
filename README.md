# CS2 Access

Speaks the Cities: Skylines II menus through NVDA and makes them usable from the keyboard and with a controller. Version 0.1 covers the menus:
- the start: the user agreement, What's new, loading,
- the main menu and the Paradox account panel (Login, Terms of Use, Privacy Policy), the login dialog,
- New Game: game mode, map selection with each map's details, map options (city name, theme, game mode, the options, tutorials),
- Options, every tab, including Show advanced, key bindings and the Modding tab,
- Credits (all lines, at your own pace),
- the pause menu, Save Game, Options from the pause menu,
- dialogs (confirmations, the display settings question, the exit dialog),
- the Paradox Mods window (Featured, Browse and the other tabs).

In the city, the interface around the map is covered too:
- the top-left buttons (Info Views, Advisor, Pause Menu) and the social buttons (Chirper, Followed Citizens, Event Journal, Radio),
- the top bar: City Information, Map Tiles, Progression, and every toolbar menu (Zones, Roads, Electricity and the rest), with each road and building by its real name and its description on F1,
- the bottom bar: City Economy, Transportation Overview, City Statistics, Topography, Underground, Photo Mode, Pause or Play, Game Speed, the clock and date, the weather, the city name, Population, Money and Happiness,
- the panels these open (Economy, Statistics, Info Views, the encyclopedia and so on), with their tabs and expandable sections.

Version 0.2 adds playing the city from the keyboard alone, like RimWorld Access: a map cursor on the arrow keys, a build menu on Tab, and Space to build at the cursor (see Playing on the map with the keyboard).

## Playing on the map with the keyboard

In the city the map works like RimWorld Access: a cursor you move cell by cell with the arrow keys, a build menu on Tab, and Space to build at the cursor. One cell is 8 meters, the size of a zoning cell. North is always up: the camera turns north and follows the cursor.

The cursor has the keys whenever the map is in front. When a panel, menu or dialog opens (the pause menu, an information panel, Economy), the keys go to it as before, and come back to the map when it closes ("Map" and what is under the cursor).

**F1** on the map says the keys for what you are doing right now (the map, or the road, zone or building tool you have). A new, empty city starts with a short tip on where to begin.

Moving:
- **Arrows**: one cell north, south, east or west. Each move says what is there: "Lilac Street, Two-Lane Road", "EU Low Density Housing zone, empty", "Empty land, zonable" (beside a road, ready for zoning), "Empty land", "Water". Buildings say their problems: "12 Oak Street, EU Low Density Housing, no power, water or sewage connection", and the game's own warning icons over them ("Garbage piling up", "Not enough customers"). Hold to keep moving.
- **Control+Arrows**: jump. By default 10 cells ("10 cells. Empty land").
- **Shift+Up / Shift+Down**: switch the jump between a set distance and "to the next change" (stops on the first cell that is different: the next road, the end of a zone, the shore; with nothing different for 120 cells it goes the 120 cells).
- **Shift+Left / Shift+Right**: jump distance one cell shorter or longer; with **Control**, ten.
- **Alt+C**: where the cursor is, in meters from the map centre.

Finding things (the scanner, as in RimWorld Access):
- **Page Down / Page Up**: the cursor goes to the next or previous thing, nearest first: "Moore Street, Two-Lane Road. 120 meters north-west. 2 of 9". Distances are from where you started.
- **Control+Page Down / Control+Page Up**: what to look for: Roads (one entry per street), Road ends (the open ends of roads, where to carry a street on; in a new city these are where the map's starting roads end), Zones (one entry per street and kind of zone: "EU Low Density Housing, 368 cells, 2 empty, along Cherry Street"; "Not zoned, 42 cells, along Elm Street" shows where there is room to zone), Homes, Shops and offices, Industry, Services (power, water, schools, police...), Problems (buildings without power, water or sewage, abandoned or burning, or with one of the game's warning icons), Water (the nearest shore in each direction, for a pump or outlet).
- The list starts again from where the cursor is whenever you have moved it yourself.

Building:
- **Tab**: the build menu: the game's toolbar (Zones, Roads, Electricity, Water and the rest, and the Bulldozer), one menu at a time.
  - **Up / Down** move inside the menu you are in ("Roads, menu, 4 of 16"). At the first or last entry they stay there and say it again; they don't wrap round.
  - **Enter** goes into a menu ("Roads. Small Roads, menu, 1 of 9"), and on a road, zone or building picks it. **Right** also goes into a menu.
  - **Escape** goes back out to the menu you came from; at the top it closes the build menu. **Left** and **Backspace** also go back out.
  - **Home / End** first and last in the menu, letters jump to a name in it, **F1** the description. Locked things say what unlocks them ("Signature Buildings, locked, unlocks at milestone 2"; a building may say "needs Elementary School"). Buildings say their cost, roads, pipes and lines their cost per 8 meters ("Two-Lane Road, costs 32 per 8 meters").
  - **Tab** closes the build menu at once. It always opens at the main level, on the menu you used last ("Build menu. Roads, menu, 4 of 16"); Enter then goes straight down to what you picked before.
- **Space** (or **Enter**) with a tool: use it at the cursor.
  - Roads, pipes, power lines: Space sets the start, move (each move says how far: "Empty land. 80 meters from the start"), Space again builds the piece ("Built, 96 meters") and the next piece starts there. Then you hear what both ends joined: "Start joined, carrying on Valley Street; end open, not joined to another road", "Start joined to Fawn Lane; end joined to Oak Street". **Shift+Page Up / Page Down** raise or lower it, for bridges and tunnels.
  - Buildings and other objects: Space places it. **Shift+Space** looks around the cursor (up to 80 meters) for the nearest spot where the game accepts it without warnings, moves the cursor there and says where ("Found a place 11 meters south-east. Space places it"); any key stops the search. Handy for water pumps at a shore. **Q / E** turn it 45 degrees ("Facing east, 90 degrees"). Next to a road a building lines up with the road by itself.
  - Bulldozer: when the game asks "Are you sure you want to bulldoze this building?", the question is read; Enter on Yes removes it.
  - Zones: zoning goes on the cells along roads. Each time you hear how many cells changed ("Zoned 90 cells", "Nothing changed; it was zoned already").
    - Fill (the game's default): Space zones every connected cell like the one at the cursor, up to the roads around it. That can be several streets at once, and it can zone over other zoning.
    - Marquee (Shift+Tab), for an exact rectangle: Space at one corner, move ("3 by 4 cells"), Space at the other corner. Start a cell or two away from the road's centre, on "Empty land, zonable" or a zone.
    - Paint: Space starts painting, move, Space stops.
    - The zone tool remembers its mode between uses; Shift+Tab says which one you are on.
    - Fill off the zonable cells says "No zonable land here" and does nothing. "Nothing changed" after Marquee or Paint means the area was zoned that way already or had no zoning cells.
  - Bulldozer: Space removes what is at the cursor.
  - When the game won't place it there, you hear why ("Can't place: No groundwater", "Can't place: Road required") and nothing is clicked. Moving with a tool says when the spot becomes blocked, and "Can place here" when it is free again.
  - The mouse pointer stays in the middle of the screen and the camera puts the cursor's cell right under it, looking almost straight down, so the game's tools always aim at the cursor and no hill or tall building can get in the way (the pointer is only moved while the game window is in front). Space also waits a moment until the tool is really aiming at the cell, so a click never lands somewhere else.
- **Shift+Tab**: the tool's next mode (roads: Straight, Simple Curve, Continuous, Grid...; zones: Fill, Marquee, Paint).
- **Delete**: Bulldozer on or off (the game's **B** works too).
- **Escape**: the game's own: clears a road start, leaves the tool ("Two-Lane Road off"); with no tool, the pause menu.

Looking:
- **Enter** with no tool: open the information panel of what is at the cursor (the game's own panel, read like the others; it starts on the building's status, not its rename box). Escape closes it.
- **Enter on a building with a problem** opens the fix list instead: "Small Medical Clinic: Lack of Labor. What is wrong: Lack of Labor, 1 of 5". Up and Down go through it (it stops at the ends), Enter does the entry, Escape closes. First the problems, each with the game's own explanation ("The company cannot find enough employees"), then the fixes that fit, such as "Zone more homes: open Residential zones in the build menu", "Go to the nearest land that is not zoned", "Build more power: open Electricity in the build menu", "Go to the nearest power plant", "Build a landfill", "Bulldoze it, so it can be rebuilt"; then "Open its information panel" and Close. The fixes that open the build menu put it right on the menu you need. Control+Page Down to Problems and then Enter is the quickest way through a city's troubles.
- **H**: the **City helper**. It does, with the game's own tools, what you would otherwise do by hand, and says what it did. Up and Down go through it (it stops at the ends), Enter chooses, Escape goes back and closes. Any key stops a job that is running.
  - **Tell the helper what to build or do** (the very first entry): Enter, then type what you want in plain words, then Enter. Each letter is said as you type it, and each word when you press Space; Backspace says what it deleted; Up reads back what you typed; Control+V pastes; Control+Up brings back your last request; Escape cancels. What it can do:
    - **Build**: "build me a small city grid with 3 housing zones near the water", "add two schools and a fire station", "zone 4 blocks of shops", "put a block of shops along Valley Street", "zone 3 blocks of homes on the new streets", "build a new street for industry", "buy land".
    - **Say what the city needs** in your own words: "my people are sick" (healthcare), "there is a lot of crime" (police), "we have no water", "I need more jobs" (industry and shops), "the city needs more people" (homes), "make the city greener" (parks near the homes, once parks are unlocked).
    - **Delete**: "delete the windmill", "remove all the water towers", "bulldoze this" (what is at the cursor), "remove Oak Street", "remove zoning along Oak Street", "dezone here", "dezone the industry" or "remove all office zoning" (that kind of zoning in the whole city), "clear the abandoned buildings", "delete all buildings", "delete all roads", "delete the entire city" (everything built on your land: buildings, roads, pipes and power lines; the highways, the roads out of the map and the map's own landmarks stay). Buildings go in batches: the bulldozer is held down while the cursor moves from one to the next, so a whole city goes in seconds; if it would pass over anything you did not ask to delete, it cancels that batch and does them one at a time instead. Before anything is removed it says exactly what would go ("This will remove 1 building (Windmill). Press Enter to go ahead, or Escape to cancel"; "This will remove the industrial zoning in the whole city, 221 cells"); only Enter goes ahead. When there is nothing to remove it just says so ("No office zoning in the city to take off"). Then it bulldozes them one by one (the game's own "are you sure" question is answered for you, since you said yes) and puts the cursor back.
    - **Anything in the build menu by name**: "build a park", "place two bus stations here", "build a small coal power plant", "build a windmill here", "add a post office". It finds the entry whose name matches best (a real building before a prop, so "park" is never a park bench; a plain building before a signature one; if all are locked it says which unlocks first and when: "Tiny Park is locked: unlocks at milestone 4, needs Parks & Recreation") and builds it in a good place, near the cursor with "here", or "near the houses", "near the industry", "away from the homes". When a service building you name is locked, it says so and builds the best one of that service you can have now: "Hospital is locked. Building the best healthcare building you can have now instead".
    - **Roads, pipes and lines from the cursor**: "build a four lane road north 200 meters", "lay a water pipe east 100 meters", "build a gravel road south". It starts on the street nearest the cursor (within 48 meters) so the new road joins it, and the cursor ends at its far end.
    - **Budgets and taxes**: "set the education budget to 120", "raise the police budget", "lower the garbage budget", "set residential tax to 12", "set office tax to 8", "raise taxes".
    - **Fix**: "fix my city", "sort out the problems": joins cut-off roads, builds what is missing or short, clears ruins, zones what demand asks for.
    - **Find**: "take me to the sewage outlet", "where is Oak Street" (a street goes to its nearest point, not to a building on it): moves the cursor there and says how far.
    - **Ask**: "how is my city doing?" (the overview), "what's wrong with my city" (fixes it), or with the AI any question about the city.
    - **Other**: "raise taxes", "lower taxes", "switch on City Promotion", "pause the game", "resume the game", "speed up".
    - It says what it understood, does it step by step saying each result, and "Finished: ..." once all of it is done (also the work a step adds as it goes, like fixing). Quick things (a tax, a budget, the speed, finding something, the overview) just say their result. Any key stops it.
    - **The grid skill**: "a small grid" is 3 by 2 blocks of 112 meters (lots six cells deep on every side; 80 meters where there is no room for that), medium 4 by 3, large 5 by 4, or "4 by 2", on free, dry, gently sloping land of your own near what you asked for, never over roads or buildings, joined to your streets by two roads. If the game refuses both joining roads it tries up to six others until the new streets reach the city's, and says so if none works. Zoning asked for in the same request goes on the new streets.
    - **Blocks**: a block of zoning is one side of a street between two crossings. The game cuts each side into several pieces; the helper zones all the pieces of a side, so "3 blocks of homes" zones three whole street sides.
    - **Fast first:** almost every request ("build power", "delete the windmill", "fix my city", "dezone the industry", "my people are sick", "pause the game", "build a hospital", "shops along Valley Street", "build a small grid with 3 housing zones near the water", "how is my city doing") is understood at once by the mod itself, in a fraction of a second. Anything else goes to the AI (a few seconds). While the AI thinks, the game draws fewer frames so the AI gets the graphics card; it goes back to normal as soon as the answer comes. The AI model is loaded when you open the typing box, so it is ready by the time you press Enter.
    - **The AI runs on your computer.** The words are understood by an AI model running locally with Ollama, so nothing is sent over the internet while you play and nothing is billed. To set it up once, double-click **CS2 Access - set up local AI** on the desktop (or run `tools\setup-local-ai.ps1`): it installs Ollama and downloads the model qwen2.5:14b (about 9 GB; it suits your graphics card). For a smaller model run `setup-local-ai.ps1 -Model qwen2.5:7b`. The model in use is written in `%LOCALAPPDATA%\CS2 Access\local-model.txt`; change it there to use another Ollama model. If Ollama is installed but not running, the helper starts it. The first request after starting the game takes longer while the model loads.
    - Without the local AI, a Claude API key is used if one is set up (`%LOCALAPPDATA%\CS2 Access\anthropic-key.txt` or `ANTHROPIC_API_KEY`); without either, the helper reads your words itself (the common words above work) and says so.
    - The planner is a small program of its own (`planner\CS2AccessPlanner.exe` in the mod's folder), so the game never waits for it.
  - **Do what the city needs** (at the top) lists what is needed now and does it all, one job after another: "Do what the city needs: connect 2 buildings; build electricity, sewage, garbage; clear 1 abandoned or destroyed; zone shops". When nothing is needed it says so.
  - **Zones**: what the city asks for ("Zones: needed for shops. Demand: homes high, shops high, industry medium, offices locked"). Enter asks you, one step at a time:
    1. **What**: "Zone what the city asks for" (does it all for you), or Homes, Shops, Industry, Offices, each with its demand and how many cells are zoned and still empty, or Remove zoning.
    2. **Which zone**: every zone of that kind in the build menu ("EU Low Density Housing, recommended for the demand now", "EU Low Density Waterfront Housing", "EU Medium Density Row Housing, locked, unlocks at milestone 1").
    3. **How much**: 1, 2 (recommended), 3, 5 or 8 blocks (a block is one side of a street between two crossings, up to six cells deep), or all the free land along the street at the cursor.
    4. **Where**: where it fits best (homes next to homes and away from industry and pollution, shops near the homes, industry next to industry and away from homes, offices near the shops), nearest the cursor, or along the street at the cursor ("Along Moore Street").
    
    Afterwards you hear what was zoned and where: "Zoned 84 cells of homes: homes on Moore Street 37 meters south-east; homes on Moore Street 49 meters south-west". "Where it fits best" builds a new street first when there is no free land. "Zone what the city asks for" does not zone more of a kind while plenty is zoned and empty, nor again a few minutes after zoning it.
    - **Remove zoning**: take the zoning off the block at the cursor, or all along the street at the cursor ("Took the zoning off 42 cells"). Buildings standing on it leave.
  - **Connections**: buildings cut off from power, water or sewage because their road is not joined to roads that have it ("1 building without power on Fieldcrest Street"). Enter offers "Join them all: power lines and pipes", each line on its own ("a power line 142 meters"), or "join with a road" (carries everything, and traffic). This is the "wire or pipe it" skill: normally roads already carry power, water and sewage, so it is only needed for roads that are not joined to the rest of the city.
  - **Abandoned and destroyed**: Enter clears every abandoned, condemned, collapsed or burned-down building with the bulldozer, so new ones can grow.
  - **Streets**: how many free zonable cells your roads have, and "Build a new street for homes" or "for industry": a straight street, 160 meters where there is room, on from a road end or off the side of a street at a right angle, on dry land of your own, clear of buildings and at least 44 meters from other roads (a full zoning depth on both sides). If the game refuses one place it tries the next best.
  - **Money**: balance, income, expenses, profit or loss, the tax rate and any loan ("Money: 1,932,218; income 102, expenses 10,470 a month, a loss of 10,368; taxes 10 percent"). Enter: raise or lower taxes by 1 percent, take a loan (with what it costs a day and how much the city can borrow), pay the loan back. The Economy panel (Z on the map) has each tax, the service budgets and fees.
  - **Policies**: every city policy, on or off, with the game's description of what it does; Enter switches one ("City Promotion, on"). Locked ones say so.
  - **Land**: how many map tiles are yours and how many you can buy now; Enter buys the tile next to your land nearest the homes and says what it cost.
  - **Notifications**: the latest notifications, newest first, and "Read Chirper posts aloud: on" (Enter switches it off and on).
  - **The systems**: Electricity, Water, Sewage, Garbage, Healthcare, Deathcare, Fire, Police, Education, each with how it is doing ("Electricity: enough, makes 6 megawatts, uses 950 kilowatts", "Healthcare: locked, unlocks at milestone 1"). Enter lists what you can build for it, best first (the cheapest unlocked one is "recommended"; schools: the next level the city has none of), then "Go to the nearest" one. Enter on a building builds it in a good place: "Built Windmill beside Moore Street, 34 meters east of where you were. The cursor is on it", and what it cost.
  - Where it builds: power plants, landfills and sewage plants by the industry and away from homes; groundwater pumps and water towers away from industry and pollution; cemeteries a little away from the homes; clinics, schools, fire and police stations where homes are not covered yet (a second fire station goes to the homes far from the first); water pumps and sewage outlets on the shore, apart from each other. It never builds on zoned land or at the end of a road if there is another place, and only where the building's front touches a road of the city's own street network, so it is always joined up. When no road comes near the water it first builds a road to the shore and a short piece along it.
  - **How this works** in the helper explains all of this again.
  - The fix list (Enter on a building with a problem) offers the same skills for that problem: "Build a power plant for me", "Join this road to power for me, with a power line", "Zone what the city asks for, for me", "Clear every abandoned and destroyed building", "Build a clinic for me, near the homes"...
  - Not done by the helper yet: high-voltage power lines and transformers, building upgrades, service fees (use the Economy panel, Z), districts, public transport lines.
- **Enter on a road** (no tool) opens the City helper with the road first: "Cypress Street, traffic flowing freely. It carries water, sewage and power to every building beside it; there is nothing to pipe or wire", then "Open the road's information panel", then the helper as above.
- **Notifications** are read aloud as they happen, after whatever is being said, and kept: **Alt+N** says the latest, and each press goes one further back ("Chirper: Giselle Martin: They're really talking up the city lately... 2 back, 14 in all"). What is read:
  - Chirper posts, with who wrote them ("Chirper: Robert Chapman: I love all the #sunlight we are getting!"). They can be switched off in the City helper, Notifications.
  - Milestones and everything they unlock ("Milestone 1 reached: Tiny Village. Unlocked 40: Healthcare & Deathcare, Garbage Management, Small Medical Clinic, ...").
  - Fires ("Fire! 12 Oak Street is burning, 240 meters north-east"), and the event journal (disasters and other city events).
  - Money running low or the city going into debt, and when it is fine again.
  - Shortages of power, water and sewage and when they end, and each new kind of warning over buildings (see Alerts below).
  
  Loading a city reads nothing old: it takes stock quietly for a few seconds first.
- **Number keys**, as in RimWorld Access, one topic about the cursor's cell each:
  - **1** what is here: on a road, also its traffic ("Traffic flowing freely, 90 percent", or busy, slow, jammed); for a building, its level and condition, residents ("4 residents in 1 household"), businesses and workers ("3 of 10 workers"), or "empty, nobody has moved in".
  - **2** power: "Powered, 1.2 of 1.2 kilowatts", "not connected to power" (with what to check), "has no power: the city makes too little", or for a power plant what it makes; then the city's total ("City: makes 12 megawatts, uses 950 kilowatts, enough").
  - **3** water and sewage, the same way, for the building and the city.
  - **4** land: whether it is your land ("Not your land yet: buy this map tile with M"), the zone and whether the cell is built, empty or blocked, water depth, height.
  - **5** the nearest city services from the cursor, with distance and direction: fire, police, health, education, garbage...
- **K**: everything about what is at the cursor at once. **N**: the city's electricity, water and sewage. **L**: speaking each cell on or off.
- **O**: city overview: population, happiness, money, milestone ("Milestone 2, next is milestone 3 at 4,800 XP, you have 4,110"), the average traffic, and demand for homes, shops, industry and offices (none, low, medium, high).
- **Money**: with limited money every road, building and zone says what it cost a moment after it is built: "Cost 640; 999,360 left". Bulldozing says the refund.
- **M** (Map Tiles, once it is unlocked): Space on land that is not yours chooses that map tile and says its price ("Chosen, costs 120,000, upkeep 500 a month") or why it can't be bought (not enough money, no permits left); F10 and the panel's Purchase button buy it. Not tested yet: no test city reached the milestone that unlocks it.
- **Alerts**: when the city runs short of electricity or water, or sewage backs up, you hear "Alert: not enough electricity", and "Power is enough again" once it is fixed. **Alt+A** says the alerts now: shortages, how many buildings have no power, water or sewage connection, and how many show each of the game's warnings ("Lack of Labor at 19 buildings. Garbage piling up at 3 buildings"). When a kind of warning first shows up in the city you hear it once: "Alert: Garbage piling up, 2 buildings".
- **T**: time, date and game speed. **Space** with no tool pauses; **Shift+1 / Shift+2 / Shift+3** set the speed (as in RimWorld Access; the number keys without Shift are the info keys above); both are said.
- **F10**: switch to the buttons around the map (the top and bottom bars, the toolbar) and read them with the menu keys; F10 again goes back to the map. The game's shortcuts open their panels from the map too: **Z** Economy (its tax rates, service budgets and fees are sliders: Left and Right change them, Shift for 5 at a time), **I** Info Views (a list of the overlays: Electricity, Water, Traffic...; each says its city totals), **V** Statistics, **X** Transportation, **C** City Information, **P** Progression, **I** Info Views, **M** Map Tiles.

### A first city, step by step

What the test city was built with, all from the keyboard (on the first map, Archipelago Haven):
1. The map's starting roads lead in from the highway: Control+Page Down to Road ends, Page Down to "Valley Street, open end, Four-Lane Divided Road".
2. Tab, Roads, Small Roads, Two-Lane Road. Space on the road end, Control+Down three times, Space: a main street. Cross streets the same way from points along it.
3. Tab, Zones: homes (Residential), shops (Commercial) and industry. Shift+Tab to Marquee, then a rectangle beside each street: Space two cells from the road, move along it and six cells deep, Space.
4. Power, water and sewage: H, then Enter on "Build what is missing". The roads carry power, water and sewage to every building. (By hand: Electricity, Wind Turbine, Space beside a road; Control+Page Down to Water for the nearest shore, a road to it, and a Water Pumping Station between the road and the water.)
5. Services: once unlocked, H and "Build what is missing" again, or Enter on one system to choose which building.
6. Grow: zone more as demand asks (O), and use H whenever an alert says something runs short.
7. N says whether there is enough power and water; Control+Page Down to Problems lists any building missing something; O says what the city needs more of.

While the cursor has the keys, the camera keys (W A S D, Q E, T G) don't move the camera; **R / F** and the mouse wheel still zoom. With a controller the cursor is off and the mod reads what is under the middle of the screen instead (see The map below).

## Install

1. Build: `dotnet build CS2Access.csproj -c Release`
2. Copy into the game: `powershell -ExecutionPolicy Bypass -File install.ps1`
   This puts `CS2Access.dll`, `nvdaControllerClient.dll` and `cs2access.js` in
   `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\CS2Access`.
3. Start the game as usual. You hear "CS2 Access loaded".

Remove it with `install.ps1 -Uninstall`.

## Keys

- **Up / Down**: previous or next item. Everything on the screen is an item, text too, so you can read descriptions and documents line by line. The list wraps.
- **Tab / Shift+Tab**: next or previous thing you can use now (skips text, and buttons that are unavailable such as "Continue Game" with no save; the arrows still reach those).
- **Home / End**: first or last item. In long documents like the user agreement, End goes to the OK button.
- **Control+Down / Control+Up**: next or previous group (a section heading, or the next panel or column).
- **Enter or Space**: use the item: press a button, tick a checkbox, open a dropdown, select a map or tab, start typing in a text field.
- **Left / Right**:
  - sliders: change the value; hold **Shift** for bigger steps,
  - dropdowns in Options: previous or next choice without opening the list,
  - tabs and page dots: previous or next tab or page.
- **Page Up / Page Down**: previous or next tab (Options tabs, map list, What's new pages, Paradox Mods tabs). **Control+Page Up / Page Down**: the second row of tabs (Keyboard / Mouse / Misc in Options, Input).
- **Escape**: the game's own Back.
- In the city, a button that opens a panel or menu (Economy, Roads...) moves you into it and says its name; pressing the button again closes it. Buttons that switch something on or off (Bulldozer, Topography, Pause, Game Speed) say their new state.
- **Expandable sections** ("Road Basics, expander, collapsed"): Enter, or Right to open and Left to close.
- **F1**: description of the item (the text the game shows when the mouse rests on it).
- **F2**: read everything on the screen.
- **F3**: say the screen name and the current item again.
- **Control+F12**: write what the mod sees to the log (for fixing problems).

The game also uses the arrows and Enter for its own menu navigation. When the mod handles one of those keys, it drops the game's matching action from that same key press, so a key press does one thing only. The mod does not change the game's input settings or block anything for a controller. Escape still works as the game's Back.

## The map

In the city, the mod reads what is under the game's pointer: the mouse, or with a controller the middle of the screen (the same point the game's tools use). Move the camera (W A S D, or the left stick) and what passes under the pointer is spoken once it stays put for a moment:
- buildings: address or name, zone or type, and any problem: "26 Lilac Street, EU Low Density Housing, no power connection, no water connection", "under construction", "abandoned", "on fire",
- roads: "Lilac Street, Two-Lane Road"; ends and crossings: "Intersection of Fawn Lane and Elk Lane",
- land: "EU Low Density Housing zone, empty" (or "built"), "zonable, not zoned, empty" next to a road, "Unzoned land", "Water".

When something under the pointer changes (a house finishes building, loses power), it is spoken again.

Keys in the city:
- **K**: everything about what is under the pointer: level, power ("electricity 0 of 0.6 kilowatts"), water, sewage, condition, renters, the zone of the land, height.
- **N**: the whole city's electricity, water and sewage: production or capacity against demand, and whether it is enough.
- **L**: automatic reading on or off.
- **J**: put the mouse pointer in the middle of the screen. The mod also does this when a city loads, so the pointer is on the map and not over a panel.

Only problems are said while moving, so a powered house is just its name and zone; K says "powered" and the numbers.

### Dropdowns

Enter opens the list on the current choice ("Simple, 2 of 4, selected"). Up and Down move through it, Enter picks one and returns to the dropdown, Escape closes it unchanged.

### Typing

Enter on a text field (city name, save name, search) starts typing. Each character is spoken as it goes in, and Backspace says what was deleted. Up, Down or Tab leave the field and move on; Enter or Escape leave it.

## Controller

The game has its own controller navigation and the mod follows it: whatever the controller moves to is spoken, and changes you make with it (sliders, switches) are spoken as values.
- **D-pad**: move. **A**: select. **B**: back (also closes a panel). **X**: secondary action.
- **LB / RB**: switch tabs. **LT / RT**: switch the main category.
- **Right stick**: scroll.
- **Start**: search in Options, start the game in New Game.

When a controller is in use, the game hides some mouse-only buttons (like the Back arrow at the top of screens); use B instead.

## Logs

`%LOCALAPPDATA%\CS2 Access\cs2access.log` has everything spoken, the game's key bindings at startup, and errors. The previous two sessions are kept next to it.

## Development

- `launch.ps1 -Debug` starts the game with the UI debugger (port 9444).
- `tools\load.ps1` runs the current `ui\cs2access.js` in the running game without restarting; `tools\key.ps1` sends keys to it; `tools\items.ps1` lists what it would read. Speech from these tools is muted.
- The installed `cs2access.js` is also re-run automatically when the file changes.
- With `-uiDeveloperMode`, the mod adds a test gamepad driven from the debugger, for example `engine.trigger('cs2access.devpad', 'add; press South; stick 0 1; wait 0.2; stick 0 0; pads; campos')`. Results go to the log (lines starting with DEVPAD).
- `tools\newcity.ps1` starts a test city; `tools\testcity.ps1` also builds a road and zones housing beside it; `tools\hudtest.ps1` presses city buttons through the mod and reports what was said and opened.
- More test commands: `mute 1` / `mute 0` (the mod logs speech instead of speaking), `goto X Z [Y]` (move the camera), `findroads`, `here` (what the map reader sees, to the log), `key K` (a key press on the keyboard device), `center`.

## Status

Checked in the game:
- Main menu, user agreement and policy documents, What's new (pages, Don't show again), login dialog, Credits.
- Options: all tabs read; dropdown choices with Left/Right and through the list; sliders; checkboxes; Show advanced; the display settings confirmation; F1 descriptions.
- New Game: all three steps, map list and details, checkboxes and radio buttons, Theme dropdown.
- Pause menu, Save Game screen, Options from the pause menu.
- Paradox Mods: Featured and Browse.
- Arrow and Enter key presses are no longer acted on twice (the game's matching action is dropped in the page; tested with simulated actions).
- The city: every button on the screen was pressed through the mod, opened what it should, and closed again (Info Views and its list, Advisor, Pause Menu, Chirper, Followed Citizens, Event Journal, Radio, City Information, Map Tiles, Progression, all toolbar menus, Bulldozer, City Economy, Transportation Overview, City Statistics, Topography, Underground, Photo Mode, Pause/Play, Game Speed, Population, Money, Happiness).
- The controller, through the game's own input path with a test gamepad inside the game: moving in the menus and the city, A to open, B to close, values read.
- The map reader, in a test city built with the test gamepad (a road, zoned housing, houses growing): roads by street name and type, intersections, zoned and unzoned land, water, houses with address, zone, construction and power, water and sewage problems; K, L, J and N with real key presses on the keyboard device.

- Keyboard play (0.2), in test cities with key presses on the game's keyboard device (`tools\keys.ps1`): cursor steps, Control jumps (distance and next change), jump settings, Alt+C, T; the build menu (all 16 toolbar menus, categories, costs, type-ahead, back out, reopening on the last pick); building a road with Space ("Built, 160 meters", the street exists afterwards); "Can't place" reasons from the game (Overlapping items, Invalid shape); zoning in Fill and Marquee modes; "No zonable land here"; Shift+Tab modes; placing a water tower and turning it in 45-degree steps; the bulldozer on a house; Enter opening a building's panel and Escape back to the map; Space pause and speed; F10 to the buttons and back (through the page's key handler).

- A whole small city built and run from the keyboard (`tools\smallcity.ps1` does it through the mod's keys): 9 roads joined to the map's starting road, homes, shops and industry by Marquee, a Water Treatment Plant, two Wind Turbines, a shore road and Water Pumping Station found with the Water scanner, a clinic, fire house, police station, elementary school and landfill. After a game day: power, water and sewage all enough, 30 to 34 homes, population 41 to 51, happiness about 70 percent, the Problems list empty or one building still connecting. The scanner (all categories), O, F1, zoning counts, "Can place here", Shift+Page Up/Down, and building panels opening on their status were used throughout.

- Game version 1.6.4f1: the game's UI engine now names keys like Down and Up by the character of their key code ("(" and "&"), so the arrows, Home, End, Page Up/Down, Delete and F1 to F12 did nothing in the menus and panels (Tab still worked). The menu script now goes by the key code first; checked in the main menu, New Game and Options.

- A medium city (`tools\medcity.ps1`, saved as Bodmin): 19 road pieces in a grid, about 90 homes, 14 shops, 15 industries, two water pumps, a water treatment plant, a coal power plant and a wind turbine, clinic, fire house, police, school, landfill. Before power: "Alert: not enough electricity" and Alt+A "66 buildings not connected to power"; when the coal plant came on, "Power is enough again". Number keys, Shift+Space finding a place for a pump, the road end announcement, problem icons ("Lack of Labor") and the bulldoze question were used in it. Found and fixed on the way: the camera's 45-degree view let hills catch the tools' aim 40 to 80 meters short (now nearly straight down), and Marquee zoning refused cells with houses on them.

- Normal game (limited money, things unlocked by milestones): money and cost reports, locked reasons, milestone progress. Economy: Budget, Taxation (tax sliders changed with the arrows), Services (budget and fee sliders). Load Game list read as "Bodmin 4, population 144, saved 27 November 2026, 04:12 AM, European". Info Views menu (I). Traffic on roads and in O.

Not checked yet for keyboard play: with a real keyboard and NVDA together (the test keys don't reach the page, so Tab, the arrows and Space being kept from the page was not tried for real); Paint zoning; "Not enough money" (the test city has unlimited money); whether "Facing" names the side the building's front faces.

Not checked yet on the map: a powered building (the test city had no power plant), offices, shops, industry and service buildings, abandoned or burning buildings.

Not checked yet:
- Real typing in a text field (city name, save name).
- Load Game (needs a saved city).
- Rebinding a key in Options, Input.
- The exit dialog with keys (testing it closed the game).
- Photo Mode: its buttons and tabs work, but its sliders can't be changed with Left and Right yet.

## Controller stick check

If the camera keeps moving after you let go of the stick, run `py -3.12 tools\stickcheck.py` with the game closed, tap the stick, and wait. It reads the controller straight from Windows and says how long the stick takes to return to centre.



