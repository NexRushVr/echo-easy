# Echo Easy

**Record yourself in VRChat, and a clone of you keeps replaying it where you stood.** Free and open source.

Echo Easy is a Unity editor tool for VRChat avatars. You pick how many clones you want and how long they loop, press a
button, and upload. In VRChat you open the Action Menu, record a few seconds of yourself dancing or posing, and a copy of
your avatar appears where you stood and keeps playing it back. Everyone who is there sees it.

No paid add-ons, no server, no account. If you can upload an avatar, you can do this.

![The Echo Easy window](docs/window.png)

## What it does

- **Loop clones:** record yourself for a few seconds, and the clone replays that loop in place. Up to 7 clones (each Swap
  button takes one of the menu's slots, and clones that carry SPS are limited to 4).
- **Still clones:** each clone freezes like a photo, with the pose and face you had when you placed it (after the same countdown),
  for pictures and group shots with yourself. Few constraints each, so you get many.
- **Clone size:** make the clones smaller or bigger than you, from a tenth of your size to five times. They stand on the floor at any size.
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

### New in 0.2.7

Tested in Unity, not yet in VRChat. The new tricks and looks are off until you turn them on.

- **Make my clones:** one button measures your avatar, sets what fits, adds the clones and runs a test build. Five ready-made setups: *Decoy*,
  *Group photo*, *Tiny crowd*, *Giant me* and *Dance loop*. *Make a test copy* gives you a copy that uploads as a new avatar.
- **Tricks in the game menu:** *Pocket* (hide a clone, put it down somewhere else), *Vanish* (you are gone for up to 8 seconds, the clone stays), *Hop* and
  *Reveal* (clones take turns, or appear one by one), *Freeze*, *Half speed* and *Backwards*, and heads that look at you or at a spot.
- **Looks:** a speech bubble that changes when people come closer; clones that pop up, grow or drop in; clones that slowly grow, turn or creep.
- **New kinds:** a *Shadow* that does what you did a few seconds ago, a *Pose reel* of four poses, and frozen clones next to looping ones.
- **Lighter:** clones that are not placed sleep: their hair physics and playback rest until you record one. There is no switch for it; you get it
  when you press *Update clones*.
- **When something stops:** the window says in words what stopped an upload, and *Copy for support* makes a text you can post.

## Goes well with

**[Echo Portals](https://github.com/NexRushVr/echo-portals)** is our other free tool: two portals you place with your own hands and walk
through. Both work on one avatar. Use Echo Portals 0.2.12 or newer with your clones.

## Requirements

- A PC VRChat avatar with a humanoid rig, in a Unity project you can already upload from (Unity 2022.3).
- VRChat Avatars SDK: tested with 3.10.5 to 3.10.7; also compiles on 3.7.6 to 3.10.0.
- [VRCFury](https://vrcfury.com) (free). Tested with 1.1437, 1.1544 and 1.1563.

## Which version for my avatar?

We put most of these on a test avatar with loop and Still clones, switched its outfit toggles in Unity and compared the clones with
the avatar. A few (face tracking, Poiyomi, Marshmallow PB) we only checked on a finished avatar. The columns from 0.2.5 on were tested in Unity
and not in VRChat yet. If something looks different in game, please [tell us](../../issues/new/choose).

**Get 0.2.7.** The tables hold for 0.2.5 and 0.2.6 too, except for what is listed under *Fixed in 0.2.6* and *Fixed in 0.2.7* below. The 0.2.4 column is there so you can see what
changes when you update.

**Outfits and toggles**

| Your avatar uses | 0.2.4 (older) | 0.2.5 to 0.2.7 (latest) |
| --- | --- | --- |
| Objects switched on and off: VRCFury, Modular Avatar *Object Toggle*, lilycalInventory, Avatar Menu Creator for MA, or your own animator layers | Works. Outfits left on in Unity can all show on clones | Works |
| Color, material or shape toggles: VRCFury, Modular Avatar *Material Setter* / *Shape Changer* / *Blendshape Sync*, lilycalInventory, or your own animator layers and blend trees | Clones keep the colors and shapes from Unity | Works with *Clones wear every outfit* on (it is by default). A Still clone keeps the face mesh's shapes from when you placed it |
| Toggles that switch only the *renderer*, not the object | Clones don't follow them | Works when that object holds only the mesh and has no on/off toggle of its own. If it starts off, the toggle must be in your avatar's own FX controller |
| Clothes on their own armature: VRCFury *Armature Link*, Modular Avatar *Merge Armature* | Works | Works |
| Props linked to a bone: VRCFury *Armature Link*, Modular Avatar *Bone Proxy* | The prop can float next to the clone | Works |

**Tools that change your body or meshes**

| Your avatar uses | 0.2.4 (older) | 0.2.5 to 0.2.7 (latest) |
| --- | --- | --- |
| Modular Avatar *Shape Changer* (Delete), *Mesh Cutter* or *Scale Adjuster* on your body | Clones keep the body from Unity | Works, also by toggle with *Clones wear every outfit* on. Not when that mesh also has an SPS plug |
| AAO *Remove Mesh By BlendShape*, *Freeze BlendShape* | Clones keep the whole mesh, and don't follow shape toggles | Works |
| AAO *Merge Skinned Mesh* | Not yet: merged clothes that have their own armature are missing on clones, and shape toggles on a merged mesh don't reach them | Works. Not when your face mesh is merged, or something you hide on clones |
| Mesh simplifiers: Meshia, lilNDMFMeshSimplifier | Clones keep the full mesh | Works |
| TexTransTool *AtlasTexture*, Avatar Compressor | Works, but clones don't follow color and shape toggles | Works |
| Modular Avatar *Floor Adjuster*, Floor Adjuster *by skeleton* or *by scale* | Works | Works |
| AAO *Trace And Optimize*, d4rkAvatarOptimizer | Skipped while clones are on | Skipped while clones are on |

**Everything else**

| Your avatar uses | 0.2.4 (older) | 0.2.5 to 0.2.7 (latest) |
| --- | --- | --- |
| GoGo Loco (VRCFury or Modular Avatar version) | Works | Works |
| Face tracking (VRCFT templates) | Works. Ears it moves stay still on clones | Works. Ears it moves stay still on clones |
| Avatar Limb Scaling | Works. Clones keep the arm and leg length from Unity | Works. Clones keep the arm and leg length from Unity |
| [Echo Portals](https://github.com/NexRushVr/echo-portals) | Add the clones **first**, then Echo Portals. Not with Echo Portals 0.2.7 (see below) | Works, in any order. Use Echo Portals 0.2.12 or newer (see below) |
| Poiyomi, lilToon | Works | Works |
| Marshmallow PB | Not tested | Builds, and the body matches you in Unity |
| SPS with VRCFury 1.1437 (SPS 2) | Clones can carry SPS | Clones can carry SPS (off at start on new setups). Their plug is set up to bend too, and plain mesh toys and sockets your menu moves work |
| SPS with newer VRCFury (SPS 3) | Clones have no SPS | Clones have no SPS |

Several at once work too from 0.2.5 on: we tested GoGo Loco together with Modular Avatar or lilycalInventory toggles, a mesh tool and a
texture tool on one avatar.

### Problems in versions before 0.2.5

**Bones you moved or turned by hand in Unity:** in 0.2.4 and older, and in the 0.2.5 betas, *Add clones* and *Update clones* put arm, leg, hip and
other body bones back to where the model file has them. Bones you only resized are not affected. 0.2.5 leaves your bones alone. It can't bring back
changes that are already lost: set those bones again or take them from a backup, then press *Update clones*.

**Echo Portals and clones on one avatar:** if Echo Portals was there first, every clone gets a second body when you open a portal.
Update Echo Easy to 0.2.5 and upload again.

**Upload stops with "a non-Echo layer comes after the swap body layer":** Echo Portals 0.2.7 does this when a looping clone can swap places.
Update Echo Easy to 0.2.5.

**An update that changes nothing:** after updating with the `.unitypackage` or VCC, Unity could keep running the older Echo Easy. 0.2.5 loads
correctly over any older version.

### Clones with Echo Portals 0.2.11 or older

**0.2.9 or older:** a clone can vanish while it replays a longer walk or while you go back through the orange portal, and a portal copy can stay
visible while you swap places.

**0.2.11 or older, clones that carry SPS (VRCFury with SPS 2, for example 1.1437):** if Echo Portals was set up before the clones existed, or was set up with its version
0.2.9 or older, the upload of a looping clone can stop with an error (Echo Easy 0.2.6 names Echo Portals in it). A clone that does
upload, Still or looping, can show a stray copy of its toy or socket at the orange portal.

For both: update Echo Portals to 0.2.12 and upload again. You do not have to add your clones or portals again.

### Fixed in 0.2.6

0.2.5 has these problems and 0.2.6 fixes them. Update Echo Easy and upload again. You do not have to add the clones again; only if a plug and a
socket sit on the same object, press **Update clones** once first. 0.2.6 is tested in Unity, not yet in VRChat.

- **Clones that walk:** on avatars with merged meshes (for example by AAO) or meshes without a root bone in the skeleton, a looping clone can vanish
  while it replays a walk and the spot where you placed it is out of view.
- **A plug and a socket on the same object** stop the build. Until you update, put them on two objects.
- **Two versions of a toy on one SPS plug:** if both start on in Unity, or your menu switches only the renderer, clones can show both. 0.2.6 fixes this
  when all versions on the plug are switched the same simple way.
- **While you swap places with a clone,** a toy that you hide by its renderer stays visible on the body you wear. 0.2.6 hides
  it there too, except on a plug where one of the toy versions is on *Hide on clones*.
- **Someone who joins after you placed a clone** (clones that carry SPS): for them that clone's toy and SPS parts can be switched on at your own
  hips until you place the clone again.

### Fixed in 0.2.7

0.2.6 has these problems. 0.2.7 is tested in Unity, not yet in VRChat.

- **Still clones can be missing for other players** whose game updates your avatar slowly. After updating, press **Update clones** and
  upload again.
- **Uploads for Android and iOS** with clones that carry SPS can stop with an unclear error. 0.2.7 leaves all clones out of phone uploads; your PC
  version keeps them.
- **An object of your own directly under your avatar** whose name begins with "Echo" and ends with "_Anchor" is deleted by *Add clones* and
  *Update clones*. On 0.2.6, rename it first.
- **Ctrl+Z right after *Add clones* or *Update clones*** empties the clones' animator, and the next build stops. On 0.2.6, press **Update clones** to repair it.
- **With Modular Avatar and clones that carry SPS,** if the toy or its second version was off in Unity when you added the clones: a clone can show two
  versions of a toy at once, clothes in the same folder as a toy can stay on the clone, and a toy with its own constraint can stop the build of a Still
  clone. 0.2.7 fixes the constraint, and shows the right version in many more setups, as long as your menu switches all versions the same way, by
  their mesh renderer (the object itself stays on). It doesn't fix every setup.

**Not fixed yet:** with two versions of a toy in two folders, both off in Unity when you add the clones, and a separate toggle that
hides the main mesh, a clone can show only a small part of the toy, or no toy at all. In Unity, switch on the folder of the
version that has the hide toggle, leave the other one off, and press **Update clones**. Then press Play and check that the toy is still off on
your own avatar at the start.

Clones can also still show two versions of a toy when your menu mixes ways of switching them (one by its renderer, one as an object), or when another
toggle hides them through a folder. And when you hide the toy, a clone can keep showing it.

<details>
<summary>Versions we tested with</summary>

VRCFury 1.1437, 1.1544 and 1.1563 (1.1426 with older Echo Easy versions) · Modular Avatar 1.18.7, 1.19.5 and 1.20.1 · AAO 1.9.26 · Poiyomi Pro 11.0.42 ·
lilToon 2.3.4 and 2.4.1 · lilycalInventory 1.5.2 · Avatar Menu Creator for MA 1.39.0 · Meshia 3.3.1 · lilNDMFMeshSimplifier 0.3.0 · TexTransTool 1.0.2 ·
Avatar Compressor 0.9.0 · Floor Adjuster 1.1.2 · GoGo Loco 1.8.6 · Avatar Limb Scaling 1.2.0 · VRCFT templates 7.0.5 ·
Echo Portals 0.2.6 to 0.2.16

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

1. **Tools > Echo Easy**, drag your avatar into *Your avatar*. If it is on VRChat already, press *Make a test copy*: you then work on a copy that
   uploads as a new avatar instead of replacing yours. Press *Start*.
2. Pick what you want to do (*Dance loop* is a good first one) and press *Make my clones*. Wait for "Your clones are ready".
3. Save the scene, check that your copy is the avatar picked in the VRChat SDK window, and upload as usual.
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
- **Still clones:** the clone type is set for the whole avatar, but looping clones can have frozen ones next to them (*Of these, frozen*). Echo Easy adds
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
  `EchoHUD...`, or *Remove clones* and *Update clones* will treat them as clone parts.
- **Optimizers:** *AAO Trace And Optimize* and *d4rkAvatarOptimizer* would take the clone rig apart, so the upload skips them
  while clones are on.

## Something wrong?

[**Report a problem**](../../issues/new/choose): a short form asks what you did and what happened. *Copy for support* in the Echo Easy window makes a text you can
paste there. **Read it before you post it:** names and file paths that Echo Easy finds are replaced, but one can slip through. The raw
report files (button at the bottom of the window) are not cleaned: they contain your avatar's name, object names, your settings, version
numbers and error messages, which can include file paths from your PC. Attach only what you are happy to make public.

## License and credit

Apache License 2.0 ([LICENSE](LICENSE)). Use it, change it, share it, build on it, for free or commercial work.

If you redistribute Echo Easy or a modified version, the license asks you to include a copy of the license and to carry over
the attribution notices from the [NOTICE](NOTICE) file ("Echo Easy by NexRush") that apply to what you share (section 4). Clips and avatars you make with it need no credit, but a
shout-out is always appreciated.

Made by NexRush ([@nexrushvr on X](https://x.com/nexrushvr)). Built AI-assisted, end to end.

Not affiliated with VRChat Inc. or VRCFury.
