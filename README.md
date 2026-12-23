# Echo Easy

**Record yourself in VRChat, and a clone of you keeps replaying it where you stood.** Free and open source.

Echo Easy is a Unity editor tool for VRChat avatars. You pick how many clones you want and how long they loop, press a
button, and upload. In VRChat you open the Action Menu, record a few seconds of yourself dancing or posing, and a copy of
your avatar appears where you stood and keeps playing it back. Everyone in the instance sees it.

No paid add-ons, no server, no account. If you can upload an avatar, you can do this.

![The Echo Easy window](docs/window.png)

## What it does

- **Loop clones:** record yourself for a few seconds, and the clone replays that loop in place. Up to 7 clones (each Swap
  button takes one of the menu's slots, and clones that carry SPS are limited to 4).
- **Still clones:** each clone freezes like a photo, with the pose and face you had when you placed it (after the same countdown),
  for pictures and group shots with yourself. Few constraints each, so you get many.
- **Clone size** (0.2.5 beta 5): make the clones smaller or bigger than you, from a tenth of your size to five times. They stand on the floor at any size.
- **Swap places:** your body shows up at a clone's spot and the clone takes yours, then you swap back.
- **You pick the trade-off:** more poses per second gives smoother motion, a longer loop records more, more clones put more
  of you in the room. Four presets set it for you: *Longest loop*, *Most clones*, *Smoothest* and *Still poses*.
- **Numbers before you upload:** *Quick check* measures your avatar so the window's estimate matches the real build, and
  *Test build* checks the full setup against VRChat's limits.
- **Your face stays alive:** a loop clone's face follows yours live (talking, blinking, expressions) when your avatar's face mesh
  is set in its descriptor; the body is recorded. A Still clone keeps the face it froze with: expressions, hand-gesture faces
  and face tracking that your avatar's FX animator drives on the face mesh.
- **Countdown and indicator:** a 0 to 10 second countdown before recording, and a small light on your palm or in front of you
  that shows the state.
- **Easy to remove:** *Remove clones* takes everything Echo Easy added back off your avatar.
- **SPS:** with the older VRCFury SPS (tested on VRCFury 1.1437), clones can carry your SPS parts. They start
  switched off: turn them on per clone in the game menu, or tick *Clones start with SPS on* before you add the clones. With
  SPS 3 (newer VRCFury, tested 1.1544) the clones are added without them, and the window says so.

## Requirements

- A PC VRChat avatar with a humanoid rig, in a Unity project you can already upload from (Unity 2022.3).
- VRChat Avatars SDK: tested with 3.10.5 to 3.10.7; also compiles on 3.7.6 to 3.10.0.
- [VRCFury](https://vrcfury.com) (free). Tested with 1.1437, 1.1544 and 1.1563.

## Which version for my avatar?

We put most of these on a test avatar with loop and Still clones, switched its outfit toggles in Unity and compared the clones with
the avatar. A few (face tracking, Poiyomi, Marshmallow PB) we only checked on a finished avatar. **0.2.5 is a beta** and has not been
tried in VRChat yet, so that goes for every 0.2.5 row. Tell us how it goes on yours.

If your avatar has color, material or shape toggles, props linked to a bone, outfits left on in Unity, or one of the body or mesh
tools below, get **0.2.5** (turn on *Show pre-release packages* in ALCOM / VCC). Otherwise 0.2.4 works as well.

**Outfits and toggles**

| Your avatar uses | 0.2.4 (stable) | 0.2.5 (beta) |
| --- | --- | --- |
| Objects switched on and off: VRCFury, Modular Avatar *Object Toggle*, lilycalInventory, Avatar Menu Creator for MA, or your own animator layers | Works. Outfits left on in Unity can all show on clones | Works |
| Color, material or shape toggles: VRCFury, Modular Avatar *Material Setter* / *Shape Changer* / *Blendshape Sync*, lilycalInventory, or your own animator layers and blend trees | Clones keep the colors and shapes from Unity | Works with *Clones wear every outfit* on (it is by default). A Still clone keeps the face mesh's shapes from when you placed it |
| Toggles that switch only the *renderer*, not the object | Clones don't follow them | Works from beta 5, when that object holds only the mesh and has no on/off toggle of its own. If it starts off, the toggle must be in your avatar's own FX controller |
| Clothes on their own armature: VRCFury *Armature Link*, Modular Avatar *Merge Armature* | Works | Works |
| Props linked to a bone: VRCFury *Armature Link*, Modular Avatar *Bone Proxy* | The prop can float next to the clone | Works |

**Tools that change your body or meshes**

| Your avatar uses | 0.2.4 (stable) | 0.2.5 (beta) |
| --- | --- | --- |
| Modular Avatar *Shape Changer* (Delete), *Mesh Cutter* or *Scale Adjuster* on your body | Clones keep the body from Unity | Works, also by toggle with *Clones wear every outfit* on. Not when that mesh also has an SPS plug |
| AAO *Remove Mesh By BlendShape*, *Freeze BlendShape* | Clones keep the whole mesh, and don't follow shape toggles | Works |
| AAO *Merge Skinned Mesh* | Not yet: merged clothes that have their own armature are missing on clones, and shape toggles on a merged mesh don't reach them | Works from beta 5. Not when your face mesh is merged, or something you hide on clones |
| Mesh simplifiers: Meshia, lilNDMFMeshSimplifier | Clones keep the full mesh | Works |
| TexTransTool *AtlasTexture*, Avatar Compressor | Works, but clones don't follow color and shape toggles | Works |
| Modular Avatar *Floor Adjuster*, Floor Adjuster *by skeleton* or *by scale* | Works | Works |
| AAO *Trace And Optimize*, d4rkAvatarOptimizer | Skipped while clones are on | Skipped while clones are on |

**Everything else**

| Your avatar uses | 0.2.4 (stable) | 0.2.5 (beta) |
| --- | --- | --- |
| GoGo Loco (VRCFury or Modular Avatar version) | Works | Works |
| Face tracking (VRCFT templates) | Works. Ears it moves stay still on clones | Works. Ears it moves stay still on clones |
| Avatar Limb Scaling | Works. Clones keep the arm and leg length from Unity | Works. Clones keep the arm and leg length from Unity |
| Echo Portals | Add the clones **first**, then Echo Portals. Not with Echo Portals 0.2.7 (see below) | Works from beta 5, in any order. Older betas: same as 0.2.4 |
| Poiyomi, lilToon | Works | Works |
| Marshmallow PB | Not tested | Builds, and the body matches you in Unity |
| SPS with VRCFury 1.1437 (SPS 2) | Clones can carry SPS | Clones can carry SPS (off at start on new setups) |
| SPS with newer VRCFury (SPS 3) | Clones have no SPS | Clones have no SPS |

Several at once work too on 0.2.5: we tested GoGo Loco together with Modular Avatar or lilycalInventory toggles, a mesh tool and a
texture tool on one avatar.

**Echo Portals and clones on one avatar, before 0.2.5 beta 5:** if Echo Portals was there first, every clone gets a second body when you open a portal.
Remove Echo Portals, add the clones, then install Echo Portals again. Do the same when you press *Update clones*.

**Before 0.2.5 beta 5: upload stops with "a non-Echo layer comes after the swap body layer"?** Echo Portals 0.2.7 does this when a looping clone can swap places.
Update to 0.2.5 beta 5, or update Echo Portals to 0.2.8. If your avatar also has SPS, only beta 5 fixes it. On older versions, turn off *can swap* for every clone and update the clones as above.

Still open: if the clones were there before Echo Portals and you swap with one while a portal is open, the portal's copy of that clone stays visible.

<details>
<summary>Versions we tested with</summary>

VRCFury 1.1437, 1.1544 and 1.1563 (1.1426 with older Echo Easy versions) · Modular Avatar 1.18.7, 1.19.5 and 1.20.1 · AAO 1.9.26 · Poiyomi Pro 11.0.42 ·
lilToon 2.3.4 and 2.4.1 · lilycalInventory 1.5.2 · Avatar Menu Creator for MA 1.39.0 · Meshia 3.3.1 · lilNDMFMeshSimplifier 0.3.0 · TexTransTool 1.0.2 ·
Avatar Compressor 0.9.0 · Floor Adjuster 1.1.2 · GoGo Loco 1.8.6 · Avatar Limb Scaling 1.2.0 · VRCFT templates 7.0.5 ·
Echo Portals 0.2.6, 0.2.7 and 0.2.8

</details>

## Install with ALCOM / VCC

1. Add the [VRCFury listing](https://vcc.vrcfury.com) first.
2. Add the Echo Easy listing at <https://nexrushvr.github.io/vpm/index.json>.
3. Open your project's package manager in ALCOM or VRChat Creator Companion (VCC) and install **Echo Easy**. For beta
   versions, enable **Show pre-release packages**.

**Switching from the `.unitypackage`?** In Unity, delete `Assets/EchoEasy` first and **keep `Assets/Echo Easy Clones`**.
Then install Echo Easy in ALCOM or VCC. Use only one installation method per project. If you already installed both,
delete `Assets/EchoEasy`, then remove and reinstall Echo Easy in ALCOM or VCC.

## Install with the `.unitypackage`

1. Download `EchoEasy-<version>.unitypackage` from [Releases](../../releases).
2. **Work on a copy of your avatar:** back up the project, duplicate your avatar in the scene (Ctrl+D), and on the copy press
   *Detach (Optional)* on its Pipeline Manager so it uploads as a new avatar.
3. Double-click the package with your project open and press *Import*.

**Updating:** If you installed Echo Easy through ALCOM or VCC, update it there. If you installed it from a
`.unitypackage`, import the newer `.unitypackage`.

## Use it

1. **Tools > Echo Easy**, drag your avatar copy into *Your avatar*, press *Start*.
2. Press *Quick check*, then a goal (*Longest loop* is a good first one).
3. Press *Add clones to my avatar*, then *Test build*, wait for "Test build passed", save the scene and upload as usual.
4. In VRChat: Action Menu > **Clones** > **Place 01**. After the countdown, move until the recording ends. Turn *Place 01* off to
   remove the clone.

**Filming tip:** other players don't see the indicator light, but your own camera and recordings do. Set
*Clones > Settings > Indicator* to *Off* before you film.

The full guide with every step is in [docs/guide.html](docs/guide.html) (download it and open it in a browser).

## How it works

Each clone is a second copy of your avatar's meshes on its own skeleton. For each of 21 humanoid bones (body, head, eyes),
VRChat constraints take a snapshot of your pose many times a second while you record, then play those snapshots back in a
loop, anchored where you stood. Everything runs inside your avatar's own animator: two synced bits per clone (a few more for swap and SPS)
tell everyone's game when to record and when to play, and each player's game records your synced movement itself. No OSC, no external app.

## Limits

- **VRChat allows 2,000 constraints per avatar.** Every pose of every recorded bone uses one, so loop length × poses per
  second × clones has to fit. A typical avatar gets about 10 seconds at 8 poses a second for one clone. The window shows the
  numbers and won't let you go over.
- **People who join later don't see a clone you already placed.** Place it again and they will.
- **Still clones:** the clone type is set for the whole avatar, so one avatar can't mix Still and loop clones. Echo Easy adds
  no blinking to Still clones (a blink animation in your avatar's own FX still plays). Face parts that follow your voice volume
  or how far you pull a controller trigger stay live. Each Still clone copies the animator layers that move your face, and
  every viewer's game runs those copies, so many Still clones on a face-tracked avatar cost more. A face animation that plays
  over time by itself (a loop or a timed sequence) keeps playing on the clone. Each viewer's game takes its own snapshot, so a
  mouth caught mid-word can differ a little between viewers. An expression your animator keeps on by itself after the gesture
  that started it has ended, and the switches for whether face or eye tracking is on, are not frozen.
- **The clone's fingers** hold the shape they had when the recording started (the *Hands* option can record them, for a
  shorter loop).
- **Outfits:** clones wear every outfit on your avatar, also clothes added on their own armature with VRCFury *Armature Link*
  or Modular Avatar *Merge Armature*, and follow your toggles (Still clones too): objects on and off, materials and colors, and
  shapes like a body that shrinks under clothes. On a Still clone, shapes on the face mesh, and shapes that only move together with it,
  keep what you had when you placed it. So if your body and face are one mesh, the body shape stays as it was while clothes over it
  still switch. A clone mesh you gave another material in Unity keeps it (if only some of its materials are different, color and
  value toggles still reach it), so press *Update clones* after you change your own materials or shapes in Unity. On clones
  without SPS, a plug keeps the material it has in Unity. In 0.2.4 the clones could
  show every outfit you left visible in Unity: update Echo Easy and upload again. Turn off
  *Clones wear every outfit* to keep only what is on when you add the clones (fewer meshes on each clone); press *Update clones* after
  changing it. Toggles that turn only the renderer on and off are followed too, when that object holds nothing but the mesh and has
  no on/off toggle of its own (if it starts off, the toggle must be in your avatar's own FX controller). Clones added with 0.2.3 or older keep the outfits they were added with until you press *Update clones*.
  The clothes' own PhysBones (a skirt, a jacket) are not on the clones. A piece of clothing the clones can't follow (its bones
  can't be matched to the clone) is left off the clones, and off your body while you swap with one: the test build and the Console
  say which. Turn on *Stop the upload if a clone can't wear something* to stop the upload instead.
  Clothes you keep out of the upload (tagged *EditorOnly*, or VRCFury *Delete During Upload*) are not on the clones either.
- **Plain-mesh props** (some glasses, hats, held items), particles and lights are not on the clone. The window lists them.
- **Very Poor rank:** clones are a lot of meshes and constraints, so friends may need *Show Avatar*.
- **PC only.** Not for Quest or phones.
- **Object names:** Echo Easy finds its own parts by name. Don't name your own objects `OCEchoRig`, `Echo..._Anchor` or
  `EchoHUD...`, or   *Remove clones* and *Update clones* will treat them as clone parts.
- **Optimizers:** *AAO Trace And Optimize* and *d4rkAvatarOptimizer* would take the clone rig apart, so the upload skips them
  while clones are on.

## Something wrong?

Open a [GitHub issue](../../issues) with what you did and what happened. *Something wrong? Open the report folder* at the
bottom of the Echo Easy window shows the tool's reports. **Read them before you post them:** they contain your avatar's name,
object names, your settings, version numbers and error messages, which can include file paths from your PC. Attach only what
you are happy to make public.

## License and credit

Apache License 2.0 ([LICENSE](LICENSE)). Use it, change it, share it, build on it, for free or commercial work.

If you redistribute Echo Easy or a modified version, the license asks you to include a copy of the license and to carry over
the attribution notices from the [NOTICE](NOTICE) file ("Echo Easy by NexRush") that apply to what you share (section 4). Clips and avatars you make with it need no credit, but a
shout-out is always appreciated.

Made by NexRush ([@nexrushvr on X](https://x.com/nexrushvr)). Built AI-assisted, end to end.

Not affiliated with VRChat Inc. or VRCFury.
