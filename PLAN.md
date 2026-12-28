# Porting RETUBED-Coop to the Quest

Upstream: https://github.com/LionManOfGod/RETUBED-Coop (MIT), checked out sparse in `work/coop_upstream`
(source and docs only). First target: 0.43.0 (482a2c2).

Goal: their BepInEx 5 / Mono plugin running on the Quest through our loader (BepInEx 6 IL2CPP, CoreCLR), speaking
their protocol unchanged, so a Quest joins RETUBED-Coop rooms on PCs (LAN / direct; Epic and Tailscale are PC-only).

## Approach: convert, don't fork

Upstream ships several releases a day and every player needs the same version. A hand port would be stale at once,
so the port is a **converter** that turns their unmodified source into a Quest build, plus a **compatibility layer**
for what the converter can't express. A new upstream release = pull, re-run, fix whatever new pattern breaks.

```
work/coop_upstream/src  --(coop_port/convert: Roslyn rewriter)-->  work/coop_quest/src
                                                                       + coop_port/compat/*.cs
                                                                       --> csc against our interop DLLs --> RetubedCoop.dll
```

## What the inventory found (0.43.0: 649 files, 101k lines)

| Area | Size | Plan |
|---|---|---|
| Game types `Footlong.*`, `TMPro`, `FMODUnity` | ~800 usings, 639 qualified refs | rename to the interop namespaces (`Il2CppFootlong.*`, `Il2CppTMPro`, `Il2CppFMODUnity`) |
| Reflection on game types: `AccessTools.Field/Property/Method` | 1045 in 218 files | compat `AccessTools`: fields are properties in IL2CPP, so `Field` returns a `FieldInfo` subclass backed by the property; methods resolve on the wrapper (Harmony IL2CPP patches those) |
| Harmony `___field` parameters | 181 in 26 files | converter: drop the parameter, read/write `__instance.field` in the body |
| `is` / `as` / casts on game objects | ~190 | converter (semantic): `TryCast<T>()` / `Cast<T>()` where the type is an IL2CPP object |
| Their MonoBehaviours | 19 types, 132 `AddComponent<>` | converter: IntPtr constructor + `ClassInjector.RegisterTypeInIl2Cpp` at start |
| Coroutines | 116 | converter: `StartCoroutine(x.WrapToIl2Cpp())` |
| UI listeners | 21 | `(UnityAction)` via `DelegateSupport` |
| LINQ over game collections | part of 1050 | compat `AsEnumerable()` for `Il2CppSystem` lists/arrays, inserted where the compiler says so |
| `BaseUnityPlugin` (BepInEx 5) | 4 files | compat base class on top of BepInEx 6 `BasePlugin` + an injected MonoBehaviour for Update etc. |
| `Footlong.PortCompat` (RETUBED's own) | `PortGameEvents` x7, `RecompPaths` x1 | compat: raise the same events from our own Harmony patches |
| Crypto: SHA256, HMACSHA256, RSACryptoServiceProvider, Aes, RandomNumberGenerator | 54 | Android CoreCLR has no working platform crypto here: managed implementations with the same API, wire-compatible with the PCs |
| Unity.Entities `GetComponentData<T>` / `HasComponent<T>` | 29 | risky on IL2CPP (generic value-type calls): check each at runtime, our native helpers if needed |
| Epic Online Services | 217 | leave out (their build already does without `COOP_EPIC`) |
| Tailscale / `Process.Start` | 52 | no processes on the Quest: guarded off, LAN / direct IP |
| Microphone / AudioClip / OnAudioFilterRead | 14 | try Unity's own on the Quest first; else our AAudio engine (mods/voice.inc) |
| Reflection.Emit (transpilers) | 16 files | CoreCLR on the Quest supports it; check each transpiler's target exists in IL2CPP form |
| Newtonsoft.Json, Concentus (Opus) | | ship the managed DLLs (NuGet) |

## Order of work

1. Converter skeleton + compat stubs; compile; drive the remaining compile errors to zero (they say what's left).
2. Load on the PC copy (Venture runs the Quest build: same IL2CPP path), then on the Quest.
3. Runtime fixes, feature by feature, against their docs/Test-plan.md.
4. Cross-play test against a RETUBED PC running the same RetubedCoop version.

Things that may never match: features that need both games to compute the same result where the PC runs Burst code
managed and the Quest natively (upstream already checks "Host hardware differs").

## Progress (2026-12-27)

Run: `coop_port/convert.sh` (converts work/coop_upstream/src -> work/coop_quest/src, builds, writes
work/coop_quest/errors.txt). Upstream is never edited.

Converter passes (coop_port/convert/Passes): Fixtures (PC test fixtures *Trial*.cs keep signatures, lose bodies),
Namespaces, Injected (MonoBehaviours -> IL2CPP-injected classes, game interfaces registered), Async (Unity
Awaitable via compat/CoopAsync), Overrides (signatures/access as the wrappers have them), Edits (coop_port/edits),
Fix (compiler-driven: Type, collections, LINQ/foreach, delegates incl. += / -=, casts, coroutines, using,
members.txt constants and dropped defaults).
Compat layer (coop_port/compat): BaseUnityPlugin on BepInEx 6 + CoopEntry, RETUBED's PortGameEvents/RecompPaths
as Harmony patches, Il2CppBridge, CoopAsync + main-thread context, stubs.

Errors: 1329 at the first body-level compile -> 380 now. Left, by subsystem:
- Unity audio 3D settings stripped (AudioSource.spatialBlend/min/maxDistance/...): proximity voice, bot voice,
  blast sounds. Quest audio is FMOD: voice playback needs FMOD or Condiment's native voice instead.
- NavMeshAgent members stripped (RaidBots): bots in raids.
- GL immediate mode, Mesh vertex-buffer API, Texture2D.Compress (GearPrint, GuideShirt, HubLanding, PlayerView):
  clothes / print / map rendering.
- Game JSON: the game's IL2CPP JsonSerializerSettings passed to managed Newtonsoft (saves, storage, transit).
- RETUBED-only game additions: ConfiguR.Port* (settings pages: OptionsPage, VoicePage, RoomPage),
  ContentLoadManager.InitializationComplete, IContentLoadRequest.Completed.
- BepInEx 5 Chainloader (Extras, HostMods, Route) -> IL2CPPChainloader.
- Smaller: Il2Cpp event delegates with object[] params (CS0123), FindFirstObjectByType(1 arg), RectInt/Vector2Int
  members, GetTemporary overloads, Microphone (voice capture: use Condiment's voice).
Not yet started: transpilers (RaidLoad, HubShopRuntime read game IL: none on IL2CPP), runtime test.
Transport is plain UDP (Networking/DatagramLink.cs): works on the Quest's .NET runtime; PC<->Quest play needs
matching protocol and content.

## Voice chat (2026-12-27): compiles
- Capture: compat/QuestMicrophone.cs gives Unity's Microphone API on Condiment's native mic (h3voice_mic/read,
  16 kHz mono = RETUBED-Coop's VoicePacket.Rate; 320-sample frames as before). One device: "Quest microphone".
- Playback: RETUBED-Coop's own FMOD path (VoiceLine on the game's speech bus; bot lines via GameSound) unchanged.
  The Unity AudioSource fallbacks are cut (edits/020_voice.txt): no 3D Unity audio on the Quest.
- Fix rule: FMOD handle types lost their (IntPtr) constructors -> `new Sound { handle = p }`.
- Untested at run time (the mod doesn't build yet). To check first: Marshal.SizeOf<CREATESOUNDEXINFO>() on the
  wrapper struct, GameSound's FMOD programmer-sound callback patch (runs on FMOD's thread), and the mic permission.
- Internet rooms use Epic Online Services only with COOP_EPIC (Windows EOS SDK); without it, direct rooms over UDP.

## Saves & storage (2026-12-27): compiles
Every save / storage / JSON file of the mod compiles (296 errors left overall, none in these files).
- compat/CoopJson.cs: all JsonConvert.SerializeObject/DeserializeObject calls (33) go here (Saves pass).
  Game objects go through the game's own IL2CPP Newtonsoft with SaveManager.GetJsonSettings(), so the JSON is
  the game's. The mod's types go through the mod's Newtonsoft with the game settings mirrored, and game
  objects/structs inside them are handed to the game serializer (Il2CppConverter).
- compat/CoopSaves.cs: SaveLedger and TakenItems derive from CoopSaveComponent instead of the game's
  VersionedJsonSaveComponent; GetOrCreateComponent<T> for them -> CoopSaves.GetOrCreate. Stored at the game's
  own path for them (scope.GetFilePath), {Version, Data} layout, written atomically on the next frame.
- compat/CoopCheckpoint.cs + edits/030_saves.txt: the work-order checkpoint's mod properties (CoopReceipts,
  CoopFlags, CoopRolls) are added to the game-written file after SaveToFile and read back after LoadFromFile.
- Passes/Equality.cs: game value types (ExternalReference ...) are fresh boxes on every read, so .NET dictionaries,
  sets, LINQ keys and == over them get CoopIl2Cpp.ValueEquality / Same (the game's Equals).
- Fix: ref/out IL2CPP delegates get generated .NET delegate types (CoopRefDelegates.Generated.cs); `il2cpp ?? list`;
  Count on read-only IL2CPP collections; SelectMany lambdas; IL2CPP -> .NET delegate; Vector*.ToString(fmt).
Runtime checks still needed: cross-play $type names for game types (PC's game assembly name vs the IL2CPP one),
game serializer handling of value-type boxes, the checkpoint file being gzip (handled both ways).

## Drawing code (2026-12-27): compiles
GearPrint, GuideShirt, HubLanding, BlastDisplay and StashPanel compile (199 errors left overall).
- The game's build trims the managed side of Unity APIs it never calls, but libunity.so still registers the native
  functions (icalls). compat/UnityNative.cs (CoopUnity) calls them by name through il2cpp_resolve_icall:
  AudioSource 3D settings, particle module setters, Camera.useOcclusionCulling, Renderer.renderingLayerMask /
  isPartOfStaticBatch, MeshRenderer.subMeshStartIndex, Texture2D.Compress, Mesh vertex-buffer setup and upload.
  Conventions (from the wrappers and the ISIL dump): X::m_Injected(IntPtr native, ...) for objects;
  XModule::m(XModule* self, ...) where the module is one field, the ParticleSystem's IL2CPP object.
  A missing icall logs once and is skipped.
- Built from kept pieces: GL.Vertex/TexCoord -> Vertex3/TexCoord3, GL constants, GetTemporary -> descriptor,
  GraphicsBuffer.GetData into .NET arrays, GetVertexAttributes from GetVertexAttribute(i), Color.grayscale,
  string property names -> Shader.PropertyToID.
- Material.GetTexturePropertyNames: the shader property list is trimmed too, so a fixed list of Unity's own
  texture slots (filtered by HasProperty). A custom shader's other maps would be missed.
- BlastDisplay stand-in sparks no longer shrink over their life (no curve API); bot voices' AudioSource fallback
  gets its 3D settings back (edit removed from 020_voice.txt).
- members.txt now takes "Type.P set = f($x, $v)", "Type.M = f($x, $args)" and "Type.M call = ..." (overloads the
  wrappers dropped); entries apply to derived types. Fix also handles static events (add_/remove_), IL2CPP objects
  as IDisposable, and using (var x = il2cppDisposable).
Runtime checks: the icall argument shapes (all inferred, none called yet), GPU read-back of the game's meshes on
the Quest (GraphicsBuffer.GetData), Texture2D.Compress on the Quest's formats.

## RaidMap (2026-12-27): compiles
173 errors left overall.
- RectInt / Vector2Int members the build trimmed (min, max, size, center, allPositionsWithin, Contains,
  new RectInt(pos, size), sqrMagnitude, Min) are plain math in CoopUnity (Unity's definitions and order).
- Fix: "Type.new call" entries for dropped constructors; f(x) on an IL2CPP delegate -> f.Invoke(x).
- edits/040_raid.txt: Weave takes the game's IProgress (it only hands it back to the game); Mods copies the
  game's layoutMods array.
Reflection on game fields: done, see "Field lookups" below. Also unchecked: an injected class overriding the
game's virtual async methods (CreateLevelLayout, PreBakeHallLighting, PostGenerateLevel).

## Field lookups (2026-12-27): converted
The wrappers make every IL2CPP field a property of the same name, so the mod's field reflection would find
nothing at runtime. Passes/Fields.cs + compat/CoopFields.cs (166 errors left overall, none from this):
- 280 AccessTools.Field / DeclaredField / Type.GetField -> CoopFields.Field: the real field if there is one,
  otherwise a FieldInfo over the wrapper property (GetValue / SetValue / FieldType work as before).
- 233 FieldRefAccess / FieldRef types -> CoopFieldRef<T,F> (typed accessor delegates); 298 uses r(o) ->
  r.Get(o) / r.Set(o, v), compound and ++ too. One `ref var` alias hand-edited (FacilityWorld.Turrets).
- 53 Traverse.Field -> CoopFields.Field(traverse, n): the property when there's no field.
- 68 Harmony ___f patch parameters (HarmonyX finds those by field) -> __instance.f, adding __instance where
  missing. The patched type comes from [HarmonyPatch(typeof(X))], TargetMethod, or the nearest typeof next to the
  patch's nameof (hand-registered patches). ref ___f: a local copy written back in a finally.
- Fix: a ref argument that's a property goes through a local (CS1620).
- Converter: $"{global::X}" reads ':' as a format, so holes with '::' are parenthesized before every re-parse.
Runtime risks: SetValue with a .NET value where the property wants an IL2CPP one (a List, an array) throws; a
missing field logs "no field T.name" once.

## PresencePlugin (2026-12-27): compiles
135 errors left overall.
- compat/Chainloader.cs: BepInEx 5's Chainloader.PluginInfos / ManagerObject over BepInEx 6's
  IL2CPPChainloader.Instance.Plugins and the mod's host object (CoopCompat.Host). PluginInfo.Instance is a plain
  object there: used as a bool it goes through CoopCompat.Alive (Unity's null for Unity objects).
- CoopUnity: QualitySettings.vSyncCount through the engine; CoopUnity.Text(FixedString*Bytes) reads the UTF-8
  text (the wrapper struct's ToString is the type name).
- Fix: `x as T` between IL2CPP classes -> TryCast; list.Cast<T>() that bound to the wrapper's pointer cast ->
  Enumerable.Cast; System.Array methods over IL2CPP arrays; IL2CPP arrays now count as IL2CPP collections.
- edits/050_presence.txt: EpicNet's stand-in Remove gets the `stay` parameter its callers pass (an upstream gap:
  the PC always builds the Epic version); Unity's MissingReferenceException arrives as Il2CppException;
  GetLootEntry gets the game's Random; the server's frame settings are restored one by one.

## Settings pages (2026-12-27): compiles
OptionsPage (the Co-op and Bosses pages) compiles; 113 errors left overall.
- compat/ConfigPages.cs rebuilds RETUBED's ConfiguR.Port* API over the game's settings app, mapped in through
  members.txt. From the game's dump: _tabs (name -> tab button), _tabInputs (name -> row GameObjects), the
  _tabButton / _vendOSToggle / _settingButton / _freeVendOSSlider prefabs, the two containers, and LoadTab(name),
  which (from its ISIL) only shows the rows in _tabInputs[name] and hides the rest. A page is a copied tab button
  that calls LoadTab plus a row set; a row is a copied prefab in the input container.
- PortPagesRequested: a postfix on ConfiguR.LoadTab and Opened, once the app is initialized (the mod's Add is
  idempotent). Unchecked until it runs: the tab button's label child, and the container layout.

## Compiles (2026-12-28): 0 errors
RetubedCoop.dll builds. Last stretch:
- Extras: SemanticVersioning referenced; PluginInfo.Instance as BaseUnityPlugin. The bundled PC mods inside Extras are
  BepInEx 5 / Mono builds and can't load here; each logs that it did not start.
- compat/UnityNative.More.cs: more trimmed Unity members through icalls (Collider.sharedMaterial via GC handle,
  Rigidbody collision mode / exclude layers, LineRenderer width curve, AudioSource.timeSamples, NavMeshAgent
  destination / path / area mask / updatePosition, Shader property lookup by UTF-16 span, MoveGameObjectToScene,
  AsyncGPUReadback.WaitAllRequests), FindFirstObjectByType<T>(inactive), block SetPixels32, components into .NET lists.
- compat/Il2CppMore.cs: Typed() (an IL2CPP object as its own wrapper / unboxed struct / string, for the game's untyped
  event data), System.Random over the game's Random, dictionaries to .NET, Without() (take the game's own handler off
  a delegate by target), CoopMatrix<T> (2D IL2CPP arrays), Children(Transform), SameObject.
- Converter rules: $T in member calls, CS0154 getters, delegate Combine/Remove and instance events, catch of IL2CPP
  exceptions (Il2CppException filtered by type name), `is string`/struct patterns via Typed, ?: between IL2CPP and
  .NET collections, handler parameters retyped for IL2CPP delegates (EventTracker), culture/format providers,
  Random. Injected pass: plain classes implementing a game interface (RemoteTarget : IAIWrite, Patient :
  IEntityHealth) become injected IL2CPP objects; constructors with parameters chained to the injector; private
  nested types named by runtime name in CoopInterfaces.Generated.cs.
- edits/060_extras.txt, edits/070_rest.txt: the one-off spots.
Known runtime gaps: the 31 Harmony transpilers (IL rewrites; IL2CPP has no IL); RaidLoad.Loot is already off.

## Transpilers replaced (2026-12-28): 0 errors
IL2CPP has no IL to rewrite, so each transpiler became a redirect (edits/080_transpilers.txt, compat/CoopRedirect.cs):
the outer game method runs in a tracked frame (prefix + finalizer), and a prefix on the inner call it made replaces
that call only inside the frame. Every inner call was checked in the ISIL to be a real call there (not inlined).
Where the game inlines a getter (Player.AIEntity / CurrentHealth / Head / StatusEffects), the player's backing
field is swapped for the call instead.
- RoomUpgrades + FriendVendo: one GetFlagValue prefix; the innermost frame picks room, squad or the vendo owner's levels;
  AddCurrency's GetCurrencyCaps -> RoomFor.
- HostMerchantFlags: FlagsSaveData's dictionary is the routed one while a routed flag is read or written (clamping,
  events and callbacks still run), its save skipped; Store.Start's read -> ReadRoot.
- OrderCredit (actor swap), SharedItems.Muscle, SharedTriggers, SceneCleanup, OrderDeliveries (FindOfferedItem, Tick's
  Give), OrderRewards (payout -> Share, currency/xp skipped once each; locked steps get an action no event has during
  OnEventTracked), RescueRoom (state machine `_ModifyLayout_d__7` on IL2CPP), HostShopRoll (SpawnItem postfix),
  HubShopRuntime (state -2 after MoveNext: a failed restock counts as done), GuestFire (IgnoreOwnColliders; the velocity
  roll is peeked by saving and restoring Random.state), GuestQuadDamage (AIEntity swap + HasEffect(Quad) postfix).
- Left as transpilers: Present / PresentMenu (RETUBED's own UI types; absent here, they return) and FastRestart
  (trial env only).
- Hook parameters retyped to the wrappers: CampaignTravel.AllowInventory, GuestTube.Before, AfterUpload,
  FriendVendo.Spawns, LightPoints.Replace (struct array as object[], IL2CPP CancellationToken).
- Il2CppMore.Typed reuses Il2CppObjectPool's wrapper (identity for ReferenceEquals); OrderDeliveries compares the
  delivery by content.
Next: load on the PC copy (Venture), then the Quest.

## Runs in Venture (2026-12-28): hosts with 0 errors
The menu and Hub load. Host connects with the save slot, the Hub player is found, the host listens on UDP 28761/28762,
and it keeps running (4 minutes hosted, then Disconnect closes the sockets). Driven by compat/CoopTestHooks.cs
(BepInEx/config/coop_press.txt = a HubStation button index; 12 Host, 14 Disconnect; >=900 runs diagnostics).
What it took, by kind (most are converter passes, so they hold for code not yet run):
- Injection: InjectorFixes; the Hider leaves members of game interfaces moved into CoopInterfaces (their IL2CPP vtable
  slots were empty -> NRE when Unity dispatched); derived classes run their game base's .ctor() (Checkpoint's
  collections were null).
- Crypto: .NET's needs native libraries Mono can't bind here. compat/CoopRsa.cs has managed RSA (PKCS#1 v1.5 SHA-256,
  XML keys), SHA-256, HMAC-SHA256, random and AES-ECB, each checked against .NET; the Crypto pass maps the types.
- Downcasts pass: casts, `as`, `is`, OfType and type switches go through IL2CPP (a wrapper is made for the static type).
  Reflected collections are IL2CPP ones. A number passed to a 1-argument IntPtr constructor (new WaitForSeconds(2),
  new Il2CppStructArray<T>(n)) is cast to the numeric constructor: it had become an object pointer (crashes in
  IsArrayBlittable / memcpy).
- Generic structs: Unity 6 shares generic code fully, and calls from .NET to shared methods that take or return a game
  struct (ExternalReference, SavedAffixment) get garbage. compat/Il2CppNative.cs reads Dictionary _entries, List _items
  and HashSet _slots natively (stride = the struct's own size: IL2CPP reports a pointer's), and writes through the
  non-generic IDictionary / IList with il2cpp_value_box. The pass routes d[k], d[k] = v, Add, Remove, ContainsKey,
  TryGetValue, list[i], foreach and HashSet Add/Remove/Contains of such collections there.
- Delegates: one taking a non-blittable struct (Action<DamageSummary>) is made as Action<IntPtr> and given the game's
  delegate class; a struct over 16 bytes arrives by address. DynamicInvoke patched (DelegateFixes).
- Identity: wrappers are made per read, so the Equality pass compares game objects by IL2CPP pointer: `==` between
  non-Unity game objects, Dictionary/HashSet keys and LINQ set operations (CoopIl2Cpp.Identity), List
  Contains/IndexOf/Remove; a struct compared with null compares the reference (it was always false on .NET).
- Harmony: `__args` doesn't compile for methods with out primitives, `__originalMethod` doesn't on IL2CPP wrappers:
  CoopRedirect keeps a slot class per tracked method (64 slots) and falls back to an instance-only frame.
  AccessTools.Method(GameType, name) where Il2CppInterop added a `params` overload made Mono abort in the binder
  (EventTracker.Track): the pass pins those lookups to the real overload (CoopIl2Cpp.Overload, no binder).
  FindOfferedItem is a native hook (compat/CoopNative.cs, IntPtr arguments only). PatchGuard.Verbose logs every patch
  target first (venture.log gets it before an abort; the BepInEx disk log is buffered).
- Loader: 256 trampolines ran out (co-op adds ~280 native detours); A64_MAX_BACKUPS is 4096 in tools/hook and in
  Condiment-Standalone. Venture runs the APK in ~/.local/share/venture/games/com.rustltd.h3vr2/200609 (libmain.so
  replaced in it; the original is backup/venture_200609.apk).
- Also: PointerGuard (a bad IL2CPP string pointer reads as null, logged once per stack), UnityNative (GraphicsBuffer
  GetData via its icall), CoopFields converts IL2CPP arrays for reflected array fields, the WristTab / FieldVendos /
  ScreenPointer edits, and the guide shirt is off (it crashed).
Left: a guest join (needs a second game: the Quest, with a loader built with the larger hook pool), the mod's voice
recordings (VoiceBank: "recordings are missing"), TypeByName with Footlong.* names, the guide shirt, and
"Assembly RetubedCoop.dll is not registered in il2cpp" (3 at load, no effect seen).
