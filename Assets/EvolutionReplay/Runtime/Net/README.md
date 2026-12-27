# Playing together

Up to four players in one live world, peer to peer. One player hosts: their PC runs the sim. Guests connect
straight to it and each plays an animal of the host's kind.

## What the players get

- **Host / Join** from the menu, the pause panel (P) and the watching panel. Guests need only the host's six
  character room code, no account.
- Guests share the host's home and village, and build, edit the village, call and give orders as the host does.
  The tribe follows whoever gave the order. The host alone picks things up, crafts, uses the studio and the world
  tools, and sets the pace.
- The journal, the chooser and the dialogs don't stop the world while others are in it. Only the host's pause does.
- When a guest's animal dies they choose an heir as usual, or are given another of the host's kind.
- When the host leaves, guests go back to the menu.

## How it connects (`EvoNet`)

1. Each side learns its public address from a STUN server (`NetStun`), on the same socket the game uses.
2. The host opens a room in galapagos-backend (`POST /rooms`) and polls it every 4 s. A guest joins with the code.
   Each gets the other's addresses. The backend carries nothing else.
3. Both send to each other at once (UDP hole punching). From then on it's LiteNetLib between them.

There is no relay. If one of the two networks refuses direct connections (some mobile and office networks do), the
guest is told so and can't join. Players' IP addresses are visible to each other.

Host and guest must have the same `EvoNet.Protocol` and gene count. **Change `Protocol` whenever a message, or
anything the mirror reads or writes, changes.**

## How the world is shared

The sim isn't lockstep-safe, so the guest's `SimRun` is a mirror (`run.mirror`): it never ticks.

| Step | Host | Guest |
|---|---|---|
| Join | `World`: seed and settings | makes the same planet, then sends `Ready` |
| | `Join`: `SimRun.MirrorFull` + `ReplayData.MirrorWrite` | `MirrorFullRead` + `MirrorRead`, before the view is built |
| Each tick | `Tick`: what changed (`MirrorShared`) + the animals near that guest (`MirrorFor`) | `MirrorApply` in place of `Tick()` (`EvoReplayDirector.SimTick`) |
| Now and then | `Land`, `Stand`, `Fire`, `Species`, `Camp`, `Tribes`, `Shapes`, `Players`, `Pace` | applied in order with the ticks |
| Guest's keys | `SimKernel.Guests`: the `ctrlUse` tail | `Hands` (20 a second), `Breed`, `Be`, `NeedBody`, `Ask` |

The host checks everything a guest says: it can only move its own animal, only be one of the host's kind, and what
it asks to build has to be allowed there.

### Guests building and leading (`EvoPossession.Together`)

The guest's menus and village view run on its own copy. What they would do goes to the host as `Ask`:

- **Calls, builds, orders, felling**: asked for once. The host does it with its own code, with the guest's animal in
  place of its own (`As`), and tells the guest how it went (`Say`).
- **The village's layout** is shared by parts (hearth, huts, torches, paths, styles, each camp building). A changed
  part goes to the host, which answers `Heard` and sends the village round. Until then the guest keeps its own
  version of that part. If two players change the same part, the last one stands. Undo takes back only your own.

Something new that can be placed or restyled needs a place in `PartWrite` / `PartRead`.

New state that a guest should see needs adding to the mirror: per animal or shared arrays in `SimRun.Mirror.cs`,
village things in `EvoPossession.Net.cs`. Anything new that changes the sim from the view must be left out for
guests (`Guest` in the director, `guest` in `EvoPossession`).

## Checking it

`EvolutionReplay.Editor.NetCheck.Mirror` (headless, about a minute): streaming leaves the host's sim bit-identical,
the guest's copy matches it, and a guest's animal obeys its keys.
