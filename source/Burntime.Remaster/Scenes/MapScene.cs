using System;
using System.Collections.Generic;
using System.Linq;
using Burntime.Data.BurnGfx;
using Burntime.Framework;
using Burntime.Framework.GUI;
using Burntime.Platform;
using Burntime.Platform.Graphics;
using Burntime.Remaster.GUI;
using Burntime.Remaster.Logic;

namespace Burntime.Remaster
{
    public class MapScene : Scene, IMapEntranceHandler, IMapNavigationScene
    {
        public override Vector2 MinimumSafeGameSize => Vector2.Zero;

        public override bool UseDiagonalGamepadNavigation => true;
        protected override bool UseGamepadDPadNavigation => false;

        public override InputAction ResolveInputAction(InputAction action) => action;

        public override bool TryGetInputAction(Key key, out InputAction action)
        {
            if (_cheatCommand.Length > 0)
            {
                if (key.IsVirtual && key.VirtualKey == SystemKey.Escape)
                    _cheatCommand = string.Empty;
                action = InputAction.None;
                return false;
            }

            return base.TryGetInputAction(key, out action);
        }

        const float NEXT_TURN_HOLD_TIME = 0.6f;
        const float CHARACTER_CYCLE_DEBOUNCE_TIME = 0.15f;

        ClassicMapView view;
        IMapGuiWindow gui;
        MenuWindow menu;
        Image _cursorAni;
        readonly DialogWindow _dialog;
        readonly Maps.MapViewOverlayHoverText _hoverInfo;
        readonly ManualWindow _manualWindow;
        bool _followKeyboardSelection;
        bool _cameraPanActive;
        bool _followPlayerAfterPan;
        float _nextTurnHoldTime;
        bool _nextTurnTriggered;
        bool _characterCycleLatched;
        float _characterCycleDebounce;
        InputPromptHandle _previousCharacterPrompt;
        InputPromptHandle _nextCharacterPrompt;
        string _cheatCommand = string.Empty;
        bool _cheatDialogActive;
        bool _menuOpenedByMouse;

        private bool _infoMode
        {
            get { if (view.Player == null) return false; return view.Player.InfoMode; }
            set { if (view.Player != null) view.Player.InfoMode = value; }
        }

        bool _debugNoTravel = false;

        public MapScene(Module App)
            : base(App)
        {
            Size = app.Engine.Resolution.Game;
            BurntimeClassic classic = app as BurntimeClassic;

            gui = classic.NewGui ? new MainUiLeftWindow(App) : new MainUiOriginalWindow(App);
            gui.OpenInventory = OnMenuInventory;
            gui.OpenMenu = () => ShowContextMenu(view.Boundings.Intersect(app.Engine.Resolution.SafeArea).Center, false);

            view = new ClassicMapView(this, App);
            gui.SetMapRenderArea(view, Size);

            view.Overlays.Add(new Maps.MapViewOverlayFlags(app));
            view.Overlays.Add(new Maps.MapViewOverlayPlayer(app));
            view.Overlays.Add(_hoverInfo = new Maps.MapViewOverlayHoverText(app));
            view.Scroll += new EventHandler<MapScrollArgs>(view_Scroll);
            view.ContextMenu += View_OnContextMenu;
            view.TouchLocationSecondary = number =>
            {
                SelectTouchLocation(number);
                TryShowLocationInfo(number);
            };
            Windows += view;

            menu = new MenuWindow(App);
            menu.Layer += 50;
            menu.ShortcutAction = OnMenuShortcut;
            menu.HeldShortcutAction = OnMenuHeldShortcut;
            menu.Hide();
            Windows += menu;

            _cursorAni = new Image(App);
            _cursorAni.Background = "burngfxani@syst.raw?24-27";
            _cursorAni.Background.Animation.Progressive = false;
            _cursorAni.Layer += 59;
            Windows += _cursorAni;
            // Font rendering adds one layer internally. Starting two below the
            // cursor keeps both prompt backgrounds and text beneath it.
            menu.ExternalPromptLayer = _cursorAni.Layer - 2;

            gui.Layer += classic.NewGui ? 40 : 60;
            Windows += gui;

            _dialog = new DialogWindow(app)
            {
                PlayMusic = false
            };
            _dialog.Position = view.Position + (view.Size - _dialog.Size) / 2 - new Vector2(0, 10);
            _dialog.Hide();
            _dialog.Layer += 55;
            _dialog.WindowHide += new EventHandler(OnDialogHidden);
            _dialog.WindowShow += new EventHandler(OnDialogShown);
            Windows += _dialog;

            InputPromptOverlay promptOverlay = new(app, Prompts,
                InputPromptColorScheme.Hud)
            {
                SidebarWidth = app.SmallDeviceUi ? MainUiOriginalWindow.CompactWidth : 0,
                CompactInlinePrompts = app.SmallDeviceUi
            };
            Windows += promptOverlay;
            Windows += _manualWindow = new ManualWindow(app, Size);
            _manualWindow.WindowShow += (_, _) => view.RequireMouseEdgeScrollReentry();
            _manualWindow.WindowHide += (_, _) => view.RequireMouseEdgeScrollReentry();
            Prompts.SuppressWhen(() => _dialog.IsVisible || menu.IsVisible ||
                _manualWindow.IsVisible);
            Prompts.Add(new InputPrompt(InputAction.Back, "...")
            {
                MouseControl = MouseButton.Right,
                TouchControl = TouchControl.LongPress
            }, () => !gui.HasHudButtons);
            view.Prompts.AddDynamic(
                () => GetLocationInfoPrompt(MouseButton.Left),
                LocationInfoPrompt("@prompts?27", MouseButton.Left),
                LocationInfoPrompt("@prompts?43", MouseButton.Left));
            view.Prompts.AddDynamic(
                () => GetLocationInfoPrompt(MouseButton.Right),
                LocationInfoPrompt("@prompts?27", MouseButton.Right),
                LocationInfoPrompt("@prompts?43", MouseButton.Right));
            view.Prompts.AddDynamic(InputPromptPosition.Primary,
                GetEnterOrTravelPrompt,
                new InputPrompt(InputAction.Primary, "@prompts?26"),
                new InputPrompt(InputAction.Action, "@prompts?25")
                {
                    MouseControl = MouseButton.Left
                });
            _previousCharacterPrompt = Prompts.Add(
                new InputPrompt(InputAction.LeftArea, ""),
                Vector2.Zero, CanShowCharacterPrompts,
                PositionAlignment.Right, PositionAlignment.Right);
            _nextCharacterPrompt = Prompts.Add(
                new InputPrompt(InputAction.RightArea, ""),
                Vector2.Zero, CanShowCharacterPrompts,
                PositionAlignment.Left, PositionAlignment.Right,
                separator: " ");
            UpdateCharacterPromptPositions();

            ConfigureMenu(true);
        }

        private void View_OnContextMenu(Vector2 position, MouseButton button)
        {
            if (!_infoMode && TryShowLocationInfo(view.HitTestEntrance(position)))
                return;

            ShowContextMenu(position, app.LastInputMode == InputMode.Mouse,
                heldTouch: app.LastInputMode == InputMode.Touch);
        }

        bool TryShowLocationInfo(int locationNumber)
        {
            ClassicGame game = app.GameState as ClassicGame;
            if (locationNumber < 0 || locationNumber >= game.World.Locations.Count)
                return false;

            Logic.Player player = game.World.ActivePlayerObj;
            Logic.Location location = game.World.Locations[locationNumber];
            if (location.IsCity)
            {
                ShowCityReport(game, player, location);
                return true;
            }
            if (CanShowCampInfo(player, location))
            {
                BurntimeClassic.Instance.InfoCity = locationNumber;
                app.SceneManager.SetScene("InfoScene");
                return true;
            }
            if (!RadioIntel.IsAvailable(player, location))
                return false;

            ShowRadioReport(game, player, location);
            return true;
        }

        void ShowCityReport(ClassicGame game, Logic.Player player, Logic.Location location)
        {
            TextHelper text = new(app, "cityinfo");
            text.AddArgument("{missing}", location.Neighbors.Count(neighbor => neighbor.Player != player));
            text.AddArgument("{neighbors}", location.Neighbors.Count);
            text.AddArgument("{total}", game.World.Locations.Count(city => city.IsCity));

            bool controlled = location.ControllingPlayer == player;
            ShowReport(player, [text.Get(controlled ? 3 : 0),
                text.Get(controlled ? 4 : 1),
                text.Get(2)], textLinesPerPage: 3);
        }

        void ShowRadioReport(ClassicGame game, Logic.Player player, Logic.Location location)
        {
            RadioReport report = RadioIntel.Create(game, player, location);
            TextHelper text = new(app, "radio");
            text.AddArgument("{location}", location.Title);
            text.AddArgument("{count}", report.Defenders);
            text.AddArgument("{food}", report.Food);
            text.AddArgument("{water}", report.Water);
            text.AddArgument("{threat}", text.Get(7 + System.Math.Max(1, report.Threat)));

            ShowReport(player, [text.Get(0), text.Get(12),
                text.Get(report.Defenders == 0 ? 1 : 13)], textLinesPerPage: 3);
        }

        void ShowReport(Logic.Player player, string[] lines, int textLinesPerPage = 2)
        {
            Conversation conversation = new()
            {
                Text = lines,
                Choices = new ConversationChoice[3]
                {
                    new(),
                    new(),
                    new() {
                        Action = new ConversationAction(ConversationActionType.Exit),
                        Text = app.ResourceManager.GetString("newburn?45")
                    }
                }
            };
            _dialog.SetCharacter(player.Character, conversation, textLinesPerPage: textLinesPerPage);
            _dialog.Show();
        }

        void ShowContextMenu(Vector2 position, bool openedByMouse, bool heldTouch = false)
        {
            _menuOpenedByMouse = openedByMouse;
            ConfigureMenu(openedByMouse);
            if (app.LastInputMode == InputMode.Touch)
            {
                Player player = ((ClassicGame)app.GameState).World.ActivePlayerObj;
                if (player.Party.Count > 1)
                {
                    menu.BeginTouchGroup();
                    menu.AddLine("@burn?356", new CommandHandler((Action)(() => { player.SelectGroup(player.Party); gui.UpdatePlayer(); })));
                    foreach (Character member in player.Party)
                    {
                        Character selected = member;
                        menu.AddLine(member.Name, new CommandHandler((Action)(() =>
                        {
                            player.SelectGroup(player.Party);
                            if (selected == player.Character) player.SelectGroup(selected);
                            else player.SelectCharacter(selected);
                            gui.UpdatePlayer();
                        })));
                    }
                }
            }
            menu.Show(position, view.Boundings, openedByMouse, heldTouch);
        }

        void ConfigureMenu(bool includeInteractionMode)
        {
            menu.Clear();
            if (includeInteractionMode)
            {
                if (_infoMode)
                    menu.AddLine("@burn?360", (CommandHandler)OnMenuTravel,
                        new(InputAction.ToggleInteractionMode));
                else
                    menu.AddLine("@burn?351", (CommandHandler)OnMenuInfo,
                        new(InputAction.ToggleInteractionMode));
            }
            menu.AddLine("@burn?367", (CommandHandler)OnMenuInventory,
                new(InputAction.Inventory)
                {
                    PreferredKeyboardControl = new Key('e'),
                    PreferredMouseKeyboardControl = new Key('i')
                });
            menu.AddLine("@burn?359", (CommandHandler)OnMenuStatistics,
                new(InputAction.Statistics));
            menu.AddLine("@burn?361", (CommandHandler)OnMenuOptions,
                new(InputAction.Options));
            menu.AddLine("@manualui?5", (CommandHandler)_manualWindow.Open);
            menu.AddLine("@burn?357", (CommandHandler)OnMenuTurn,
                new(InputAction.NextTurn) { Hold = true });
        }

        void OnDialogShown(object? sender, EventArgs e)
        {
            _cursorAni.Hide();
        }

        void OnDialogHidden(object? sender, EventArgs e)
        {
            _cursorAni.Show();

            if (!_cheatDialogActive)
                return;

            _cheatDialogActive = false;
            if (_dialog.ResultChoice < 0)
                return;

            ClassicGame game = BurntimeClassic.Instance.Game;
            game.CheatsEnabled = true;

            switch (_dialog.ResultChoice)
            {
                case 0:
                    OnFastTravel();
                    break;
                case 1:
                    RefillPlayer();
                    break;
                case 2:
                    SpawnCheatItems();
                    break;
            }
        }

        public override void OnResizeScreen(bool reload = false)
        {
            base.OnResizeScreen(reload);

            Size = app.Engine.Resolution.Game;
            _manualWindow?.CenterIn(Size);
            gui.SetMapRenderArea(view, Size);
            app.MouseBoundings = view.Boundings;
            menu.UpdatePlacementBounds(view.Boundings);
            UpdateCharacterPromptPositions();
        }

        void view_Scroll(object sender, MapScrollArgs e)
        {
            ClassicGame game = app.GameState as ClassicGame;
            game.World.ActivePlayerObj.MapScrollPosition = e.Offset;
        }

        public override bool OnKeyPress(char key)
        {
            if (app.GameState is not ClassicGame)
                return false;

            key = char.ToLowerInvariant(key);

            if (key == '/')
            {
                _cheatCommand = "/";
                return true;
            }

            if (_cheatCommand.Length > 0)
            {
                if (key == '\b')
                {
                    _cheatCommand = _cheatCommand.Length > 1
                        ? _cheatCommand[..^1]
                        : string.Empty;
                    return true;
                }

                _cheatCommand += key;
                if (_cheatCommand == "/petko")
                {
                    _cheatCommand = string.Empty;
                    ShowCheatDialog();
                    return true;
                }

                if (!"/petko".StartsWith(_cheatCommand, StringComparison.OrdinalIgnoreCase))
                    _cheatCommand = string.Empty;
                return true;
            }

            return base.OnKeyPress(key);
        }

        void ShowCheatDialog()
        {
            Conversation conversation = new()
            {
                Text = new[] { "Cheats", "" },
                Choices = new[]
                {
                    new ConversationChoice { Text = "Travel", Action = new ConversationAction(ConversationActionType.Exit) },
                    new ConversationChoice { Text = "Refill", Action = new ConversationAction(ConversationActionType.Exit) },
                    new ConversationChoice { Text = "Items", Action = new ConversationAction(ConversationActionType.Exit) }
                }
            };

            _cheatDialogActive = true;
            _dialog.SetCharacter(view.Player.Character, conversation);
            _dialog.Show();
        }

        void RefillPlayer()
        {
            view.Player.Character.Food = 9;
            view.Player.Character.Water = 5;
            view.Player.Character.Health = 100;
        }

        void SpawnCheatItems()
        {
            ClassicGame game = BurntimeClassic.Instance.Game;
            foreach (string setting in new[] { "insert_items_1", "insert_items_2", "insert_items_3" })
            {
                foreach (string id in app.Settings["debug"].GetStrings(setting))
                {
                    Item item = game.ItemTypes.Generate(id);
                    game.World.ActiveLocationObj.Items.DropAt(item, view.Player.Character.Position);
                }
            }
        }

        private void ToggleFastTravel()
        {
            if (!_debugNoTravel)
                OnFastTravel();
            else
                OnMenuTravel();
        }

        public override void OnRender(RenderTarget Target)
        {
            app.Engine.Xbr2IndividualLayer = gui.Layer;

            bool showInteractionMode = app.MouseInputVisible && !_dialog.IsVisible &&
                !_manualWindow.IsVisible &&
                (_infoMode || _debugNoTravel || CanTravelToHoveredLocation());
            if (_cursorAni.IsVisible != showInteractionMode)
                _cursorAni.IsVisible = showInteractionMode;

            if (app.MouseImage != null)
            {
                _cursorAni.Position = app.DeviceManager.Mouse.Position + new Vector2(8, 11);

                if (!BurntimeClassic.Instance.NewGui && app.MouseInputVisible &&
                    !_manualWindow.IsVisible)
                {
                    var layer = Target.Layer;
                    Target.Layer = gui.Layer - 1;
                    Target.DrawSprite(app.DeviceManager.Mouse.Position, app.MouseImage);
                    Target.Layer = layer;
                }
            }
        }

        public override void OnUpdate(float Elapsed)
        {
            ResetHeldActionsIfReleased();
            _characterCycleDebounce = System.Math.Max(0, _characterCycleDebounce - Elapsed);
            UpdateCameraPan(Elapsed);
            _hoverInfo.ShowAllEntrances = app.IsInputActionDown(InputAction.ShowEntrances);

            ClassicGame game = app.GameState as ClassicGame;
            game.World.Update(Elapsed);

            if (game.World.Time <= 0)
            {
                app.ActiveClient.Finish();
                app.SceneManager.BlendMusicThroughNextBridge();
                app.SceneManager.SetScene("WaitScene");
            }

            if (app.LastInputMode is InputMode.Mouse or InputMode.Touch)
                _followPlayerAfterPan = false;
            else if (_followPlayerAfterPan)
            {
                Vector2 position = view.Map.Entrances[game.World.ActivePlayerObj.Location.Id].Area.Center;
                _followPlayerAfterPan = !view.FollowWithinMiddleThird(position, Elapsed);
            }
            else if (_followKeyboardSelection && view.ActiveEntrance >= 0)
            {
                Vector2 position = view.Map.Entrances[view.ActiveEntrance].Area.Center;
                _followKeyboardSelection = !view.FollowWithinMiddleThird(position, Elapsed);
            }

            int selectedLocation = view.ActiveEntrance;
            var hoverLocation = selectedLocation >= 0 ? BurntimeClassic.Instance.Game.World.Locations[selectedLocation] : null;
            var player = BurntimeClassic.Instance.Game.World.ActivePlayerObj;
            gui.ExpectedTravelDays = hoverLocation is null ? 0 : player.GetTravelDays(player.Location, hoverLocation);
        }

        Logic.Location PromptLocation =>
            (app.GameState as ClassicGame).World.Locations[view.ActiveEntrance];

        bool IsPromptNavigationInput =>
            app.LastInputMode is InputMode.Keyboard or InputMode.Gamepad;

        bool HasValidPromptLocation()
        {
            ClassicGame game = app.GameState as ClassicGame;
            return view.ActiveEntrance >= 0 &&
                view.ActiveEntrance < game.World.Locations.Count;
        }

        InputPrompt? GetEnterOrTravelPrompt()
        {
            if (CanPromptEnter())
                return new InputPrompt(InputAction.Primary, "@prompts?26");
            if (CanPromptTravel())
                return new InputPrompt(InputAction.Action, "@prompts?25")
                {
                    MouseControl = MouseButton.Left
                };
            return null;
        }

        bool CanShowCharacterPrompts() =>
            app.LastInputMode is InputMode.Keyboard or InputMode.Gamepad &&
            (app.GameState as ClassicGame).World.ActivePlayerObj.Party.Count > 1;

        void UpdateCharacterPromptPositions()
        {
            const int portraitLeftOffset = -31;
            const int portraitWidth = 68;
            const int portraitGap = 2;
            const int bottomMargin = 6;
            if (app.SmallDeviceUi)
            {
                _previousCharacterPrompt.UpdatePosition(app.Engine.Resolution.SafeArea.Position + new Vector2(22, MainUiOriginalWindow.CompactPartyPromptY));
                _nextCharacterPrompt.UpdatePosition(app.Engine.Resolution.SafeArea.Position + new Vector2(44, MainUiOriginalWindow.CompactPartyPromptY));
                return;
            }
            Rect hud = gui.HasHudButtons ? new Rect(gui.Position, gui.Size)
                : new Rect(Vector2.Zero, app.Engine.Resolution.Game);
            int portraitLeft = hud.Left + hud.Width / 2 + portraitLeftOffset;
            int portraitRight = portraitLeft + portraitWidth;
            int baseline = hud.Bottom - bottomMargin;
            _previousCharacterPrompt.UpdatePosition(new Vector2(
                portraitLeft - portraitGap, baseline));
            _nextCharacterPrompt.UpdatePosition(new Vector2(
                portraitRight + portraitGap, baseline));
        }

        void CyclePartyCharacter(int direction)
        {
            Logic.Player player = (app.GameState as ClassicGame).World.ActivePlayerObj;
            Group party = player.Party;
            if (party.Count <= 1)
                return;

            if (app.LastInputMode == InputMode.Gamepad)
            {
                if (_characterCycleLatched || _characterCycleDebounce > 0)
                    return;
                _characterCycleLatched = true;
                _characterCycleDebounce = CHARACTER_CYCLE_DEBOUNCE_TIME;
            }

            int targetIndex;
            if (!player.SingleMode)
            {
                targetIndex = direction > 0 ? 1 : 0;
            }
            else
            {
                int currentIndex = 0;
                for (int i = 0; i < party.Count; i++)
                {
                    if (party[i] == player.SelectedCharacter)
                    {
                        currentIndex = i;
                        break;
                    }
                }
                targetIndex = (currentIndex + direction + party.Count) % party.Count;
            }

            Character target = party[targetIndex];
            player.SelectGroup(party);
            if (target == player.Character)
                player.SelectGroup(target);
            else
                player.SelectCharacter(target);
            gui.UpdatePlayer();
        }

        bool CanPromptEnter()
        {
            if (!HasValidPromptLocation())
                return false;
            if (app.LastInputMode == InputMode.Mouse && _infoMode)
                return false;
            return (app.LastInputMode is InputMode.Mouse or InputMode.Touch ||
                IsPromptNavigationInput) &&
                view.ActiveEntrance ==
                    (app.GameState as ClassicGame).World.ActivePlayerObj.Location.Id;
        }

        bool CanPromptTravel()
        {
            if (!HasValidPromptLocation() ||
                app.LastInputMode == InputMode.Mouse && _infoMode)
                return false;
            ClassicGame game = app.GameState as ClassicGame;
            Logic.Player player = game.World.ActivePlayerObj;
            return (app.LastInputMode is InputMode.Mouse or InputMode.Touch ||
                IsPromptNavigationInput) &&
                view.ActiveEntrance != player.Location.Id &&
                player.Location.Neighbors.Contains(PromptLocation) &&
                player.CanTravel(player.Location, PromptLocation);
        }

        bool CanPromptLocationInfo(MouseButton mouseButton)
        {
            if (!HasValidPromptLocation())
                return false;

            if (app.LastInputMode == InputMode.Mouse)
            {
                MouseButton expectedButton = _infoMode
                    ? MouseButton.Left
                    : MouseButton.Right;
                if (mouseButton != expectedButton)
                    return false;
            }
            else if (app.LastInputMode == InputMode.Touch)
            {
                if (mouseButton != MouseButton.Right)
                    return false;
            }
            else if (!IsPromptNavigationInput)
            {
                return false;
            }

            ClassicGame game = app.GameState as ClassicGame;
            return CanShowInfo(game.World.ActivePlayerObj, PromptLocation);
        }

        InputPrompt? GetLocationInfoPrompt(MouseButton mouseButton)
        {
            if (!CanPromptLocationInfo(mouseButton))
                return null;

            ClassicGame game = app.GameState as ClassicGame;
            string label = RadioIntel.IsAvailable(
                game.World.ActivePlayerObj, PromptLocation)
                ? "@prompts?43"
                : "@prompts?27";
            return LocationInfoPrompt(label, mouseButton);
        }

        static InputPrompt LocationInfoPrompt(string label, MouseButton mouseButton) =>
            new(InputAction.Secondary, label) { MouseControl = mouseButton };

        bool CanTravelToHoveredLocation()
        {
            int locationNumber = view.ActiveEntrance;
            ClassicGame game = app.GameState as ClassicGame;
            if (locationNumber < 0 || locationNumber >= game.World.Locations.Count)
                return false;

            Logic.Player player = game.World.ActivePlayerObj;
            Logic.Location destination = game.World.Locations[locationNumber];
            return destination != player.Location &&
                player.Location.Neighbors.Contains(destination) &&
                player.CanTravel(player.Location, destination);
        }

        protected override void OnActivateScene(object parameter)
        {
            _nextTurnHoldTime = 0;
            _nextTurnTriggered = false;
            _cameraPanActive = false;
            _followPlayerAfterPan = false;
            _characterCycleLatched = false;
            _characterCycleDebounce = 0;

            if (!BurntimeClassic.Instance.NewGui)
            {
                app.RenderMouse = false;
            }
            app.MouseBoundings = view.Boundings;

            ClassicGame game = app.GameState as ClassicGame;

            if (BurntimeClassic.Instance.PreviousPlayerId != -1 &&
                BurntimeClassic.Instance.PreviousPlayerId != game.CurrentPlayerIndex)
            {
                // play player changed sound
                BurntimeClassic.Instance.Engine.Music.PlaySound("sounds/change.ogg");
            }
            BurntimeClassic.Instance.PreviousPlayerId = game.CurrentPlayerIndex;

            view.Ways = (WayData)game.World.Ways.WayData;
            view.Map = (MapData)game.World.Map.MapData;
            view.Player = game.World.ActivePlayerObj;
            view.ActiveEntrance = game.World.ActivePlayerObj.Location.Id;
            _followKeyboardSelection = false;
            //if (game.World.ActivePlayerObj.RefreshMapScrollPosition)
                view.CenterTo(view.Map.Entrances[game.World.ActivePlayerObj.Location].Area.Center);
            //else
            //    view.ScrollPosition = game.World.ActivePlayerObj.MapScrollPosition;
            gui.UpdatePlayer();

            game.World.ActivePlayerObj.OnMainMap = true;

            game.MainMapView = true;

            // refresh travel/info cursor
            if (_infoMode)
                OnMenuInfo();
            else
                OnMenuTravel();

            if (BurntimeClassic.Instance.ShowManualOnNextWorldMap)
            {
                BurntimeClassic.Instance.ShowManualOnNextWorldMap = false;
                _manualWindow.Open();
            }
        }

        protected override void OnInactivateScene()
        {
            if (!BurntimeClassic.Instance.NewGui)
            {
                app.RenderMouse = true;
            }
            app.MouseBoundings = null;
        }

        public override bool OnInputAction(InputAction action)
        {
            ClassicGame game = app.GameState as ClassicGame;

            if (action == InputAction.NextTurn)
                return true;

            if (action == InputAction.Back)
            {
                ShowContextMenu(view.Boundings.Center,
                    app.LastInputMode == InputMode.Mouse);
                return true;
            }

            if (action == InputAction.Options)
            {
                OnMenuOptions();
                return true;
            }

            if (action == InputAction.Statistics)
            {
                OnMenuStatistics();
                return true;
            }

            if (action == InputAction.Inventory)
            {
                OnMenuInventory();
                return true;
            }

            if (action == InputAction.LocationInfo)
            {
                TryShowLocationInfo(game.World.ActivePlayerObj.Location.Id);
                return true;
            }

            if (action == InputAction.LeftArea)
            {
                CyclePartyCharacter(-1);
                return true;
            }

            if (action == InputAction.RightArea)
            {
                CyclePartyCharacter(1);
                return true;
            }

            if (action == InputAction.ToggleInteractionMode)
            {
                if (_infoMode)
                    OnMenuTravel();
                else
                    OnMenuInfo();
                return true;
            }

            Vector2 moveDirection = action switch
            {
                InputAction.MoveUp => new Vector2(0, -1),
                InputAction.MoveDown => new Vector2(0, 1),
                InputAction.MoveLeft => new Vector2(-1, 0),
                InputAction.MoveRight => new Vector2(1, 0),
                InputAction.MoveUpLeft => new Vector2(-1, -1),
                InputAction.MoveUpRight => new Vector2(1, -1),
                InputAction.MoveDownLeft => new Vector2(-1, 1),
                InputAction.MoveDownRight => new Vector2(1, 1),
                _ => Vector2.Zero
            };
            if (moveDirection != Vector2.Zero)
            {
                _followPlayerAfterPan = false;
                SelectLocation(moveDirection);
                return true;
            }

            if (app.LastInputMode is InputMode.Keyboard or InputMode.Gamepad &&
                action == InputAction.Action)
            {
                if (CanPromptTravel())
                    TravelToLocation(view.ActiveEntrance);
                return true;
            }

            if (app.LastInputMode is InputMode.Keyboard or InputMode.Gamepad &&
                action == InputAction.Primary)
            {
                if (CanPromptEnter())
                    TravelToLocation(view.ActiveEntrance);
                return true;
            }

            if (app.LastInputMode is InputMode.Keyboard or InputMode.Gamepad &&
                action == InputAction.Secondary)
            {
                if (CanPromptLocationInfo(MouseButton.Right))
                    TryShowLocationInfo(view.ActiveEntrance);
                return true;
            }

            Vector2 direction = action switch
            {
                InputAction.PanCameraUp => new Vector2(0, -1),
                InputAction.PanCameraDown => new Vector2(0, 1),
                InputAction.PanCameraLeft => new Vector2(-1, 0),
                InputAction.PanCameraRight => new Vector2(1, 0),
                _ => Vector2.Zero
            };
            if (direction != Vector2.Zero)
                return true;

            return false;
        }

        bool OnMenuShortcut(InputAction action)
        {
            switch (action)
            {
                case InputAction.Inventory:
                    menu.Hide();
                    OnMenuInventory();
                    return true;
                case InputAction.Statistics:
                    menu.Hide();
                    OnMenuStatistics();
                    return true;
                case InputAction.Options:
                    menu.Hide();
                    OnMenuOptions();
                    return true;
                case InputAction.ToggleInteractionMode:
                    menu.Hide();
                    if (_infoMode)
                        OnMenuTravel();
                    else
                        OnMenuInfo();
                    return true;
                case InputAction.NextTurn:
                    return true;
                default:
                    return false;
            }
        }

        bool OnMenuHeldShortcut(InputAction action, float elapsed)
        {
            bool handled = action == InputAction.NextTurn && OnHeldInputAction(action, elapsed);
            if (_nextTurnTriggered)
                menu.Hide();
            return handled;
        }

        void SelectLocation(Vector2 direction)
        {
            if (view.Map == null)
                return;

            Logic.Player player = BurntimeClassic.Instance.Game.World.ActivePlayerObj;
            int currentSelection = view.ActiveEntrance;
            Vector2 current = currentSelection >= 0
                ? view.Map.Entrances[currentSelection].Area.Center
                : view.Map.Entrances[player.Location.Id].Area.Center;

            int selected = SelectLocationInDirection(current, currentSelection, direction, player);
            if (selected != -1)
            {
                view.ActiveEntrance = selected;
                _followKeyboardSelection = true;
            }
        }

        int SelectLocationInDirection(Vector2 current, int currentSelection, Vector2 requestedDirection,
            Logic.Player player)
        {
            Vector2[] directions =
            {
                new Vector2(0, -1),
                new Vector2(0, 1),
                new Vector2(-1, 0),
                new Vector2(1, 0),
                new Vector2(-1, -1),
                new Vector2(1, -1),
                new Vector2(-1, 1),
                new Vector2(1, 1)
            };
            var candidates = new List<(int Location, Vector2 Difference, float Distance)>();
            int locationCount = System.Math.Min(view.Map.Entrances.Length,
                BurntimeClassic.Instance.Game.World.Locations.Count);

            for (int i = 0; i < locationCount; i++)
            {
                Logic.Location location = BurntimeClassic.Instance.Game.World.Locations[i];
                if (i == currentSelection ||
                    (i != player.Location.Id && !CanShowInfo(player, location) &&
                        !player.CanTravel(player.Location, location)))
                    continue;

                Vector2 difference = view.Map.Entrances[i].Area.Center - current;
                if (difference != Vector2.Zero)
                    candidates.Add((i, difference, difference.Length));
            }

            var rankings = new List<int>[directions.Length];
            for (int d = 0; d < directions.Length; d++)
            {
                rankings[d] = new List<int>();
                for (int i = 0; i < candidates.Count; i++)
                {
                    Vector2 difference = candidates[i].Difference;
                    if (difference.x * directions[d].x + difference.y * directions[d].y > 0)
                        rankings[d].Add(i);
                }
                Vector2 direction = directions[d];
                rankings[d].Sort((left, right) =>
                    GetDirectionalScore(candidates[left].Difference, direction, candidates[left].Distance)
                        .CompareTo(GetDirectionalScore(candidates[right].Difference, direction,
                            candidates[right].Distance)));
            }

            int[] assignedCandidate = new int[directions.Length];
            Array.Fill(assignedCandidate, -1);
            int[] rankingIndex = new int[directions.Length];
            var candidateOwner = new Dictionary<int, int>();
            var pendingDirections = new Queue<int>();
            for (int d = 0; d < directions.Length; d++)
                pendingDirections.Enqueue(d);

            while (pendingDirections.Count > 0)
            {
                int directionIndex = pendingDirections.Dequeue();
                while (rankingIndex[directionIndex] < rankings[directionIndex].Count)
                {
                    int candidateIndex = rankings[directionIndex][rankingIndex[directionIndex]];
                    if (!candidateOwner.TryGetValue(candidateIndex, out int owner))
                    {
                        assignedCandidate[directionIndex] = candidateIndex;
                        candidateOwner[candidateIndex] = directionIndex;
                        break;
                    }

                    float challengerAlignment = GetAlignment(candidates[candidateIndex].Difference,
                        directions[directionIndex], candidates[candidateIndex].Distance);
                    float ownerAlignment = GetAlignment(candidates[candidateIndex].Difference,
                        directions[owner], candidates[candidateIndex].Distance);
                    if (challengerAlignment > ownerAlignment + 0.001f)
                    {
                        assignedCandidate[owner] = -1;
                        rankingIndex[owner]++;
                        pendingDirections.Enqueue(owner);

                        assignedCandidate[directionIndex] = candidateIndex;
                        candidateOwner[candidateIndex] = directionIndex;
                        break;
                    }

                    rankingIndex[directionIndex]++;
                }
            }

            int requestedIndex = 0;
            for (; requestedIndex < directions.Length; requestedIndex++)
            {
                if (directions[requestedIndex] == requestedDirection)
                    break;
            }
            if (requestedIndex == directions.Length || rankings[requestedIndex].Count == 0)
                return -1;

            int result = assignedCandidate[requestedIndex] >= 0
                ? assignedCandidate[requestedIndex]
                : rankings[requestedIndex][0];

            int bestRanked = rankings[requestedIndex][0];
            if (result != bestRanked)
            {
                float bestScore = GetDirectionalScore(candidates[bestRanked].Difference,
                    directions[requestedIndex], candidates[bestRanked].Distance);
                float resultScore = GetDirectionalScore(candidates[result].Difference,
                    directions[requestedIndex], candidates[result].Distance);

                // Keep a unique directional assignment only when it remains close
                // to the best combined distance-and-angle candidate.
                if (resultScore > bestScore * 1.05f)
                    result = bestRanked;
            }

            return candidates[result].Location;
        }

        static float GetAlignment(Vector2 difference, Vector2 direction, float distance)
        {
            return (difference.x * direction.x + difference.y * direction.y) /
                (distance * direction.Length);
        }

        static float GetDirectionalScore(Vector2 difference, Vector2 direction, float distance)
        {
            const float AngularWeight = 0.75f;
            double alignment = System.Math.Clamp(GetAlignment(difference, direction, distance), -1f, 1f);
            double normalizedAngle = System.Math.Acos(alignment) / (System.Math.PI / 4.0);
            return distance * (1f + AngularWeight * (float)(normalizedAngle * normalizedAngle));
        }

        bool CanShowInfo(Logic.Player player, Logic.Location location)
        {
            return location.IsCity || CanShowCampInfo(player, location) ||
                RadioIntel.IsAvailable(player, location);
        }

        static bool CanShowCampInfo(Logic.Player player, Logic.Location location) =>
            !location.IsCity && (location == player.Location || location.Player == player);

        public override bool OnHeldInputAction(InputAction action, float elapsed)
        {
            if (action == InputAction.NextTurn)
            {
                if (!_nextTurnTriggered)
                {
                    _nextTurnHoldTime += elapsed;
                    if (_nextTurnHoldTime >= NEXT_TURN_HOLD_TIME)
                    {
                        _nextTurnTriggered = true;
                        OnMenuTurn();
                    }
                }
                return true;
            }

            Vector2 direction = action switch
            {
                InputAction.PanCameraUp => new Vector2(0, -1),
                InputAction.PanCameraDown => new Vector2(0, 1),
                InputAction.PanCameraLeft => new Vector2(-1, 0),
                InputAction.PanCameraRight => new Vector2(1, 0),
                _ => Vector2.Zero
            };
            if (direction == Vector2.Zero)
                return false;

            return true;
        }

        void ResetHeldActionsIfReleased()
        {
            bool nextTurnDown = app.IsInputActionDown(InputAction.NextTurn);
            if (!nextTurnDown)
            {
                _nextTurnHoldTime = 0;
                _nextTurnTriggered = false;
            }
            if (_characterCycleLatched &&
                !app.IsInputActionDown(InputAction.LeftArea) &&
                !app.IsInputActionDown(InputAction.RightArea))
                _characterCycleLatched = false;
        }

        void UpdateCameraPan(float elapsed)
        {
            Vector2 direction = Vector2.Zero;
            foreach (InputAction action in app.InputManager.ActionsDown)
            {
                direction += action switch
                {
                    InputAction.PanCameraUp => new Vector2(0, -1),
                    InputAction.PanCameraDown => new Vector2(0, 1),
                    InputAction.PanCameraLeft => new Vector2(-1, 0),
                    InputAction.PanCameraRight => new Vector2(1, 0),
                    _ => Vector2.Zero
                };
            }

            if (direction == Vector2.Zero)
            {
                if (_cameraPanActive)
                {
                    _cameraPanActive = false;
                    _followPlayerAfterPan = !app.MouseInputVisible;
                    _followKeyboardSelection = false;
                }
                return;
            }

            _cameraPanActive = true;
            _followPlayerAfterPan = false;
            _followKeyboardSelection = false;
            view.Pan(direction, elapsed);
        }

        public void OnMenuInfo()
        {
            _infoMode = true;
            _debugNoTravel = false;
            _cursorAni.Background = "burngfxani@syst.raw?20-23";
            _cursorAni.Background.Animation.Progressive = false;

            ConfigureMenu(_menuOpenedByMouse);
        }

        public void OnMenuTravel()
        {
            _infoMode = false;
            _debugNoTravel = false;
            _cursorAni.Background = "burngfxani@syst.raw?24-27";
            _cursorAni.Background.Animation.Progressive = false;

            ConfigureMenu(_menuOpenedByMouse);
        }

        public void OnFastTravel()
        {
            _infoMode = false;
            _debugNoTravel = true;
            _cursorAni.Background = "burngfxani@syst.raw?4-7";
            _cursorAni.Background.Animation.Progressive = false;

            ConfigureMenu(_menuOpenedByMouse);
        }

        public void OnMenuInventory()
        {
            BurntimeClassic classic = app as BurntimeClassic;
            classic.InventoryBackground = -1;
            classic.InventoryRoom = null;
            classic.PickItems = null;
            Logic.Player player = classic.Game.World.ActivePlayerObj;
            app.SceneManager.SetScene("InventoryScene",
                player.SelectedCharacter ?? player.Character);
        }

        public void OnMenuStatistics()
        {
            app.SceneManager.SetScene("StatisticsScene");
        }

        public void OnMenuOptions()
        {
            app.SceneManager.SetScene("OptionsScene");
        }

        public void OnMenuTurn()
        {
            app.SceneManager.BlendMusicThroughNextBridge();
            app.SceneManager.SetScene("WaitScene");
            app.SceneManager.BlockBlendIn();
            app.ActiveClient.Finish();
            app.SceneManager.UnblockBlendIn();
        }

        public String GetEntranceTitle(int Number)
        {
            return app.ResourceManager.GetString("burn?" + Number);
        }

        public bool OnClickEntrance(int Number, MouseButton Button)
        {
            if (app.LastInputMode == InputMode.Touch && Button == MouseButton.Left)
            {
                bool activate = view.ActiveEntrance == Number;
                SelectTouchLocation(Number);
                if (activate)
                    TravelToLocation(Number);
                return true;
            }
            Logic.Player player = BurntimeClassic.Instance.Game.World.ActivePlayerObj;
            Logic.Location clickedLocation = BurntimeClassic.Instance.Game.World.Locations[Number];

            if (Button == MouseButton.Left)
            {
                if (_infoMode)
                {
                    if (!TryShowLocationInfo(Number))
                        return false;
                }
                else
                {
                    TravelToLocation(Number);
                }
                return true;
            }
            return false;
        }

        void SelectTouchLocation(int number)
        {
            view.ActiveEntrance = number;
            _followPlayerAfterPan = _followKeyboardSelection = false;
        }

        void TravelToLocation(int locationNumber)
        {
            Logic.Player player = BurntimeClassic.Instance.Game.World.ActivePlayerObj;
            Logic.Location destination = BurntimeClassic.Instance.Game.World.Locations[locationNumber];

            if (_debugNoTravel)
            {
                player.Location = destination;
                player.Character.Position = destination.EntryPoint;
                player.RefreshScrollPosition = true;
                ToggleFastTravel();
            }

            if (player.Location == destination)
            {
                app.SceneManager.SetScene("LocationScene");
            }
            else if (player.Location.Neighbors.Contains(destination) &&
                player.CanTravel(player.Location, destination))
            {
                BurntimeClassic.Instance.Autosaves.SaveBeforeTravel();
                player.Travel(destination);
                OnMenuTurn();
            }
        }
    }
}
