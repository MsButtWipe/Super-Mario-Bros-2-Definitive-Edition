using System;
using System.Collections.Generic;

namespace Nescafe
{
    /// <summary>
    /// Represents a NTSC PPU.
    /// </summary>
    public sealed class Ppu
    {
        /// <summary>
        /// Gets an array containing bitmap data currently drawn to the screen.
        /// </summary>
        /// <value>The bitmap data.</value>
        public byte[] BitmapData { get; }

        /// <summary>Which pixels show only the color behind everything.</summary>
        public bool[] Behind { get; } = new bool[256 * 240];

        readonly PpuMemory _memory;
        readonly Console _console;

        // OAM / Sprite rendering
        readonly ushort[] _oamTag = new ushort[64];
        readonly ushort[] _startOamTag = new ushort[64];
        byte[] _oam;
        ushort _oamAddr;
        byte[] _sprites;
        int[] _spriteIndicies;
        int[] _spriteX;
        int _numSprites;

        // Where the sprites are across the picture, also beside the screen
        readonly short[] _oamX = new short[64];

        /// <summary>
        /// Gets the current scanline number.
        /// </summary>
        /// <value>The current scanline number.</value>
        public int Scanline { get; private set; }

        /// <summary>
        /// Gets the cycle number on the current scanline.
        /// </summary>
        /// <value>The cycle number on the current scanline.</value>
        public int Cycle { get; private set; }

        // Base background nametable address
        ushort _baseNametableAddress;

        // Address of pattern table used for background
        ushort _bgPatternTableAddress;

        // Base sprite pattern table address
        ushort _spritePatternTableAddress;

        // Vram increment per write to PPUDATA
        int _vRamIncrement;

        // Last value written to a PPU register
        byte _lastRegisterWrite;

        // Sprite related flags
        byte _flagSpriteOverflow;
        byte _flagSpriteZeroHit;

        // PPUCTRL Register flags
        byte _flagBaseNametableAddr;
        byte _flagVRamIncrement;
        byte _flagSpritePatternTableAddr;
        byte _flagBgPatternTableAddr;
        byte _flagSpriteSize;
        byte _flagMasterSlaveSelect;
        byte _nmiOutput;

        // NMI Occurred flag
        byte _nmiOccurred;

        // PPUMASK Register flags
        byte _flagGreyscale;
        byte _flagShowBackgroundLeft;
        byte _flagShowSpritesLeft;
        byte _flagShowBackground;
        byte _flagShowSprites;
        byte _flagEmphasizeRed;
        byte _flagEmphasizeGreen;
        byte _flagEmphasizeBlue;

        // Internal PPU Registers
        ushort v; // Current VRAM address (15 bits)
        ushort t; // Temporary VRAM address (15 bits)
        byte x; // Fine X scroll (3 bits)
        byte w; // First or second write toggle (1 bit)
        byte f; // Even odd flag (even = 0, odd = 1)

        // Tile shift register and variables (latches) that feed it every 8 cycles
        ulong _tileShiftReg;
        byte _nameTableByte;
        byte _attributeTableByte;
        byte _tileBitfieldLo;
        byte _tileBitfieldHi;

        // PPUDATA buffer
        byte _ppuDataBuffer;

        /// <summary>
        /// Current scroll address (the PPU's internal t register).
        /// </summary>
        public ushort ScrollAddress => t;

        /// <summary>
        /// Current fine X scroll.
        /// </summary>
        public byte FineXScroll => x;

        /// <summary>
        /// Base address of the background pattern table ($0000 or $1000).
        /// </summary>
        public ushort BackgroundPatternTable => _bgPatternTableAddress;

        /// <summary>
        /// Scroll address, fine X and background state the finished frame in
        /// <see cref="BitmapData"/> was drawn with. The live registers already
        /// belong to the next frame by the time a frame is shown.
        /// </summary>
        public ushort FrameScroll { get; private set; }
        public byte FrameFineX { get; private set; }
        public bool FrameHasBackground { get; private set; }

        /// <summary>
        /// The sprites the finished frame was drawn with, and where they are
        /// across the picture: below 0 or from 256 they are beside the screen.
        /// </summary>
        public byte[] FrameOam { get; } = new byte[256];
        public short[] FrameOamX { get; } = new short[64];

        /// <summary>How much lower each sprite of the finished frame really is.</summary>
        public short[] FrameOamLift { get; } = new short[64];
        readonly short[] _startOamLift = new short[64], _oamLift = new short[64];

        /// <summary>See <see cref="CpuMemory.EyeSprite"/> and <see cref="CpuMemory.DoorCloses"/>.</summary>
        public int FrameEyes { get; private set; } = -1;
        public bool FrameDoorCloses { get; private set; }

        int _eyes = -1, _startEyes = -1;
        bool _doorCloses, _startDoorCloses;

        /// <summary>
        /// The sprite that comes at a place in the order of the table, with the
        /// player's eyes right after the player (sprites 8 to 11).
        /// </summary>
        public static int SpriteAt(int place, int eyes)
        {
            if (eyes < 0) return place;
            if (eyes < 8) return place < eyes || place > 11 ? place : place < 11 ? place + 1 : eyes;
            return place < 12 || place > eyes ? place : place == 12 ? eyes : place - 1;
        }

        /// <summary>See <see cref="CpuMemory.SpriteTag"/>; for the sprites of the last frame.</summary>
        public ushort[] FrameOamTag { get; } = new ushort[64];

        /// <summary>
        /// Draws all sprites on a line. The NES only manages eight, so games
        /// take turns in leaving some out, which makes them flicker.
        /// </summary>
        public bool AllSprites { get; set; }

        /// <summary>Whether sprites are 8x16.</summary>
        public bool TallSprites => _flagSpriteSize == 1;

        /// <summary>Whether sprites are shown at all.</summary>
        public bool FrameHasSprites { get; private set; }

        /// <summary>The colours the picture was drawn with; the game changes them after the last line.</summary>
        public byte[] FramePalette { get; } = new byte[32];

        /// <summary>The extra sprites the finished frame was drawn with.</summary>
        public List<ExtraSprite> FrameExtra { get; private set; } = new List<ExtraSprite>();

        List<ExtraSprite> _startExtra = new List<ExtraSprite>();
        readonly List<ExtraSprite> _extra = new List<ExtraSprite>();
        readonly List<ExtraSprite> _lineExtra = new List<ExtraSprite>();
        readonly byte[] _startOam = new byte[256];
        readonly short[] _startOamX = new short[64];
        ushort _startScroll;
        byte _startFineX;

        readonly int[] _startChr = new int[8];
        readonly int[] _frameChr = new int[8];

        /// <summary>Reads the graphics the finished frame was drawn with; animations change them after it.</summary>
        public byte FramePattern(int address)
        {
            return _console.Cartridge.ReadChr(_frameChr[address >> 10] + (address & 0x3FF));
        }

        /// <summary>Where in the graphics ROM something the finished frame used is.</summary>
        public int FrameChr(int address)
        {
            return _frameChr[address >> 10] + (address & 0x3FF);
        }

        // Called at the top of each frame, after vblank has set up the scroll
        void BeginFrame()
        {
            FrameScroll = _startScroll;
            FrameFineX = _startFineX;
            _startScroll = t;
            _startFineX = x;

            (FrameEyes, _startEyes) = (_startEyes, _eyes);
            (FrameLook, _startLook) = (_startLook, _look);
            (FrameDoorCloses, _startDoorCloses) = (_startDoorCloses, _doorCloses);
            Array.Copy(_startOam, FrameOam, 256);
            Array.Copy(_startOamX, FrameOamX, 64);
            Array.Copy(_startOamLift, FrameOamLift, 64);
            Array.Copy(_oamLift, _startOamLift, 64);
            Array.Copy(_startOamTag, FrameOamTag, 64);
            Array.Copy(_oamTag, _startOamTag, 64);
            Array.Copy(_oam, _startOam, 256);
            Array.Copy(_oamX, _startOamX, 64);

            for (int i = 0; i < 8; i++)
            {
                _frameChr[i] = _startChr[i];
                _startChr[i] = _console.Mapper.ChrOffset(i);
            }

            (FrameExtra, _startExtra) = (_startExtra, FrameExtra);
            _startExtra.Clear();
            _startExtra.AddRange(_extra);
        }

        /// <summary>
        /// Color of a pixel in an extra sprite, or -1 where it is see-through.
        /// </summary>
        public int ExtraPixel(in ExtraSprite sprite, int column, int row, bool finished = false)
        {
            if (column < 0 || column >= sprite.Width || row < 0 || row >= sprite.Height || sprite.Note != null || (sprite.Faint && ((column + row) & 1) != 0)) return -1;

            if (sprite.Art != null)
            {
                int ink = sprite.Art[((row + sprite.Cut) * ExtraSprite.ArtSize) + ((sprite.Flags & 0x40) == 0 ? ExtraSprite.ArtSize - 1 - column : column)];
                return ink == 0 ? -1 : ink > 3 ? 0x30 : sprite.Colors != null ? sprite.Colors[ink - 1] : _memory.ReadPalette((ushort)(0x10 | ((sprite.Flags & 3) * 4) | ink));
            }

            if ((sprite.Flags & 0x40) == 0) column = 7 - column;
            if ((sprite.Flags & 0x80) != 0) row = 15 - row;

            int address = ((sprite.Tile & 1) * 0x1000) + ((sprite.Tile & 0xFE) * 16) + (row & 7) + ((row & 8) * 2);
            int bank = sprite.Bank;
            byte lo = bank < 0 ? (finished ? FramePattern(address) : _memory.Read((ushort)address)) : _console.Cartridge.ReadChr((bank * 1024) + (address & 0x3FF));
            byte hi = bank < 0 ? (finished ? FramePattern(address + 8) : _memory.Read((ushort)(address + 8))) : _console.Cartridge.ReadChr((bank * 1024) + ((address + 8) & 0x3FF));
            int color = ((lo >> column) & 1) | (((hi >> column) & 1) << 1);

            if (color == 0) return -1;

            return sprite.Colors != null ? sprite.Colors[color - 1] : _memory.ReadPalette(0x10 | ((sprite.Flags & 3) * 4) | color);
        }

        /// <summary>
        /// Is <c>true</c> if rendering is currently enabled.
        /// </summary>
        /// <value><c>true</c> if rendering is enabled; otherwise, <c>false</c>.</value>
        public bool RenderingEnabled
        {
            get { return _flagShowSprites != 0 || _flagShowBackground != 0; }
        }

        /// <summary>
        /// Constructs a new PPU.
        /// </summary>
        /// <param name="console">Console that this PPU is a part of</param>
        public Ppu(Console console)
        {
            _memory = console.PpuMemory;
            _console = console;

            BitmapData = new byte[256 * 240];

            _oam = new byte[256];
            _sprites = new byte[256];
            _spriteIndicies = new int[64];
            _spriteX = new int[64];
        }

        /// <summary>
        /// Resets this PPU to its startup state.
        /// </summary>
        public void Reset()
        {
            Array.Clear(BitmapData, 0, BitmapData.Length);

            Scanline = 240;
            Cycle = 340;

            _nmiOccurred = 0;
            _nmiOutput = 0;

            w = 0;
            f = 0;

            Array.Clear(_oam, 0, _oam.Length);
            Array.Clear(_oamX, 0, _oamX.Length);
            Array.Clear(_sprites, 0, _sprites.Length);
        }

        void CopyHorizPositionData()
        {
            // v: ....F.. ...EDCBA = t: ....F.. ...EDCBA
            v = (ushort)((v & 0x7BE0) | (t & 0x041F));
        }

        void CopyVertPositionData()
        {
            // v: IHGF.ED CBA..... = t: IHGF.ED CBA.....
            v = (ushort)((v & 0x041F) | (t & 0x7BE0));
        }

        int CoarseX()
        {
            return v & 0x1f;
        }

        int CoarseY()
        {
            return (v >> 5) & 0x1f;
        }

        int FineY()
        {
            return (v >> 12) & 0x7;
        }

        void IncrementX()
        {
            if ((v & 0x001F) == 31)
            {
                v = (ushort)(v & (~0x001F)); // Reset Coarse X
                v = (ushort)(v ^ 0x0400); // Switch horizontal nametable
            }
            else
            {
                v++; // Increment Coarse X
            }
        }

        void IncrementY()
        {
            if ((v & 0x7000) != 0x7000)
            { // if fine Y < 7
                v += 0x1000; // increment fine Y
            }
            else
            {
                v = (ushort)(v & ~0x7000); // Set fine Y to 0
                int y = (v & 0x03E0) >> 5; // y = coarse Y
                if (y == 29)
                {
                    y = 0; // coarse Y = 0
                    v = (ushort)(v ^ 0x0800); // switch vertical nametable
                }
                else if (y == 31)
                {
                    y = 0; // coarse Y = 0, nametable not switched
                }
                else
                {
                    y += 1; // Increment coarse Y
                }
                v = (ushort)((v & ~0x03E0) | (y << 5)); // Put coarse Y back into v
            }
        }

        void EvalSprites()
        {
            // 8x8 or 8x16 sprites
            int h = _flagSpriteSize == 0 ? 7 : 15;

            _numSprites = 0;
            int yPos = Scanline;

            _lineExtra.Clear();

            foreach (ExtraSprite sprite in _extra)
            {
                if (yPos >= sprite.Y && yPos < sprite.Y + sprite.Height && sprite.X > -sprite.Width && sprite.X < 256) _lineExtra.Add(sprite);
            }

            // Sprite evaluation starts at the current OAM address and goes to the end of OAM (256 bytes)
            for (int at = _oamAddr; at < 256; at += 4)
            {
                int i = _oamAddr == 0 ? SpriteAt(at / 4, _eyes) * 4 : at;
                byte spriteYTop = _oam[i];

                int offset = yPos - spriteYTop;

                // If this sprite is on the next scanline, copy it to the _sprites array for rendering
                if (offset <= h && offset >= 0)
                {
                    int across = _oamX[i / 4];
                    if (across <= -8 || across >= 256) continue; // beside the screen

                    if (_numSprites >= 8) _flagSpriteOverflow = 1;

                    if (_numSprites >= 8 && !AllSprites)
                    {
                        break;
                    } 
                    else
                    {
                        Array.Copy(_oam, i, _sprites, _numSprites * 4, 4);
                        _spriteIndicies[_numSprites] = (i - _oamAddr) / 4;
                        _spriteX[_numSprites] = across;
                        _numSprites++;
                        
                    }
                }
            }
        }

        void FetchNametableByte()
        {
            ushort address = (ushort)(0x2000 | (v & 0x0FFF));
            _nameTableByte = _memory.ReadTable(address);
        }

        void FetchAttributeTableByte()
        {
            ushort address = (ushort)(0x23C0 | (v & 0x0C00) | ((v >> 4) & 0x38) | ((v >> 2) & 0x07));
            _attributeTableByte = _memory.ReadTable(address);
        }

        void FetchTileBitfieldLo()
        {
            ushort address = (ushort)(_bgPatternTableAddress + (_nameTableByte * 16) + FineY());
            _tileBitfieldLo = _console.Mapper.ReadPattern(address);
        }

        void FetchTileBitfieldHi()
        {
            ushort address = (ushort)(_bgPatternTableAddress + (_nameTableByte * 16) + FineY() + 8);
            _tileBitfieldHi = _console.Mapper.ReadPattern(address);
        }

        // The bits of a byte, the highest first, each in 4 bits of their own
        static readonly uint[] Spread = MakeSpread();

        static uint[] MakeSpread()
        {
            uint[] spread = new uint[256];

            for (int value = 0; value < 256; value++)
            {
                for (int i = 0; i < 8; i++) spread[value] |= (uint)((value >> (7 - i)) & 1) << (4 * i);
            }

            return spread;
        }

        // Stores data for the next 8 pixels in the upper 32 bits of _tileShiftReg
        void StoreTileData()
        {
            uint palette = (uint)((_attributeTableByte >> ((CoarseX() & 0x2) | ((CoarseY() & 0x2) << 1))) & 0x3);

            // Upper 32 bits to add to _tileShiftReg: for each pixel the palette and the color
            ulong data = (palette * 0x44444444) | (Spread[_tileBitfieldHi] << 1) | Spread[_tileBitfieldLo];

            _tileShiftReg &= 0xFFFFFFFF;
            _tileShiftReg |= (data << 32);
        }

        // Updates scanline and cycle counters, triggers NMI's if needed.
        void UpdateCounters()
        {
            // Trigger an NMI at the start of _scanline 241 if VBLANK NMI's are enabled
            if (Scanline == 241 && Cycle == 1)
            {
                _nmiOccurred = 1;
                if (_nmiOutput != 0) _console.Cpu.TriggerNmi();
            }

            bool renderingEnabled = (_flagShowBackground != 0) || (_flagShowSprites != 0);

            // Skip last cycle of prerender scanline on odd frames
            if (renderingEnabled)
            {
                if (Scanline == 261 && f == 1 && Cycle == 339)
                {
                    f ^= 1;
                    Scanline = 0;
                    Cycle = 0;
                    BeginFrame();
                    _console.DrawFrame();
                    return;
                }
            }
            Cycle++;

            // Reset cycle (and scanline if scanline == 260)
            // Also set to next frame if at end of last _scanline
            if (Cycle > 340)
            {
                if (Scanline == 261) // Last scanline, reset to upper left corner
                {
                    f ^= 1;
                    Scanline = 0;
                    Cycle = 0;
                    BeginFrame();
                    _console.DrawFrame();
                }
                else // Not on last scanline
                {
                    Cycle = 0;
                    Scanline++;
                }
            }
        }

        /// <summary>
        /// How many cycles can pass until the PPU or the mapper may interrupt the
        /// CPU, or the picture begins or ends. Never too many.
        /// </summary>
        public int UntilEvent()
        {
            if (Scanline == 241 && Cycle < 2) return 2 - Cycle;
            if (Scanline is > 240 and < 261) return ((261 - Scanline) * 341) - Cycle;
            if (Cycle < 315 && _console.Mapper.MayInterrupt) return 315 - Cycle;
            if (Scanline < 240 && !_console.Mapper.MayInterrupt) return ((240 - Scanline) * 341) - Cycle;
            return Scanline == 261 && Cycle < 340 ? 340 - Cycle : 341 - Cycle;
        }

        /// <summary>
        /// Executes many PPU steps, and tells the mapper. It does the same as
        /// Step, but goes over what is alike in one go.
        /// </summary>
        public void Run(int cycles)
        {
            while (cycles > 0)
            {
                int count = 0;

                if (Scanline < 240)
                {
                    if (Cycle > 0 && Cycle < 256)
                    {
                        count = Math.Min(cycles, 256 - Cycle);
                        if (RenderingEnabled) RenderPixels(count);
                        else SkipPixels(count);
                    }
                    else if (Cycle >= 257 && Cycle < 320)
                    {
                        count = Math.Min(cycles, (Cycle < 315 ? 315 : 320) - Cycle);
                        Cycle += count;
                        if (RenderingEnabled) _oamAddr = 0;
                        if (Cycle == 315) _console.Mapper.Step();
                    }
                    else if (Cycle == 320 && cycles >= 16)
                    {
                        // The first two tiles of the next line
                        count = 16;
                        Cycle += count;

                        if (RenderingEnabled)
                        {
                            NextTile();
                            NextTile();
                        }
                    }
                    else if (Cycle >= 336 && Cycle < 340)
                    {
                        count = Math.Min(cycles, 340 - Cycle);
                        Cycle += count;
                    }
                }
                else if (Scanline != 261 && Cycle < 340 && (Scanline != 241 || Cycle > 1))
                {
                    count = Math.Min(cycles, 340 - Cycle);
                    Cycle += count;
                }

                if (count == 0)
                {
                    count = 1;
                    Step();
                    if (Cycle == 315) _console.Mapper.Step();
                }

                cycles -= count;
            }
        }

        // With rendering turned off the PPU outputs the backdrop colour.
        void SkipPixels(int count)
        {
            int at = (Scanline * 256) + Cycle;
            Array.Fill(BitmapData, _memory.Read(0x3F00), at, count);
            Array.Fill(Behind, false, at, count);
            Cycle += count;
        }

        // What the sprites show at each place of the line: the color, and the flags below
        readonly byte[] _lineColor = new byte[256];
        readonly byte[] _lineFlags = new byte[256];
        bool _lineKnown, _lineEmpty;
        const byte SpriteHere = 1, SpriteZero = 2, SpriteBehind = 4;

        /// <summary>What the sprites of this line look like has to be found out again.</summary>
        public void SpritesChanged()
        {
            _lineKnown = false;
        }

        void DrawSpriteLine()
        {
            _lineKnown = true;
            bool look = _look is ExtraSprite its && Scanline - 1 >= its.Y && Scanline - 1 < its.Y + its.Height;
            _lineEmpty = _flagShowSprites == 0 || (_numSprites == 0 && !look);
            if (_lineEmpty) return;

            Array.Clear(_lineFlags, 0, 256);
            int first = _flagShowSpritesLeft == 0 ? 8 : 0;

            for (int i = 0; i < _numSprites; i++)
            {
                if (look && _spriteIndicies[i] > 8)
                {
                    DrawLook(first); // where the player is in the order
                    look = false;
                }

                int yOffset = Scanline - 1 - _sprites[i * 4];
                int tile = _sprites[(i * 4) + 1];
                int flags = _sprites[(i * 4) + 2];

                // 8x8 sprites all come from the same pattern table as specified by a write to PPUCTRL
                // 8x16 sprites come from a pattern table defined in their OAM data
                int address = _flagSpriteSize == 1 ? ((tile & 1) * 0x1000) + ((tile & 0xFE) * 16) : _spritePatternTableAddress + (tile * 16);

                if ((flags & 0x80) != 0) yOffset = (_flagSpriteSize == 0 ? 7 : 15) - yOffset;
                address += yOffset <= 7 ? yOffset : yOffset + 8; // the next tile for 8x16 sprites

                int lo = _memory.Read((ushort)address), hi = _memory.Read((ushort)(address + 8));
                if ((lo | hi) == 0) continue;

                bool grey = (_oamTag[(_spriteIndicies[i] + (_oamAddr / 4)) & 63] & 0xC000) == CpuMemory.GreyTag;
                byte kind = (byte)(SpriteHere | (_spriteIndicies[i] == 0 ? SpriteZero : 0) | ((flags & 0x20) != 0 ? SpriteBehind : 0));

                for (int column = 0; column < 8; column++)
                {
                    int at = _spriteX[i] + column;
                    if (at < first || at > 255 || _lineFlags[at] != 0) continue; // the first sprite wins

                    int bit = (flags & 0x40) != 0 ? column : 7 - column;
                    int color = ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1);
                    if (color == 0) continue;

                    byte shown = _memory.ReadPalette(0x10 | ((flags & 3) << 2) | color);
                    _lineColor[at] = grey ? CpuMemory.Grey(shown) : shown;
                    _lineFlags[at] = kind;
                }
            }

            if (look) DrawLook(first);
        }

        void DrawLook(int first)
        {
            ExtraSprite look = _look.Value;

            for (int column = 0; column < look.Width; column++)
            {
                int at = look.X + column;
                if (at < first || at > 255 || _lineFlags[at] != 0) continue;

                int color = ExtraPixel(look, column, Scanline - 1 - look.Y);
                if (color < 0) continue;

                _lineColor[at] = (byte)color;
                _lineFlags[at] = (byte)(SpriteHere | ((look.Flags & 0x20) != 0 ? SpriteBehind : 0));
            }
        }

        // Goes on by the eight pixels of a tile, and reads the one after the next
        void NextTile()
        {
            _tileShiftReg >>= 32;
            FetchNametableByte();
            FetchAttributeTableByte();
            FetchTileBitfieldLo();
            FetchTileBitfieldHi();
            StoreTileData();
            IncrementX();
        }

        /// <summary>
        /// Whether nobody looks at <see cref="BitmapData"/> and <see cref="Behind"/>
        /// for the next frame, so that they need not be drawn. The game does not
        /// notice. Only to be changed between two frames.
        /// </summary>
        public bool Unseen { get; set; }

        // Draws pixels and reads the tiles for the next ones, within a line
        void RenderPixels(int count)
        {
            // The first sprite tells the game when the picture got to it.
            bool unseen = Unseen && (_numSprites == 0 || _spriteIndicies[0] != 0);

            if (!unseen && !_lineKnown) DrawSpriteLine();

            byte[] palette = _memory.Palette, bitmap = BitmapData, lineFlags = _lineFlags;
            bool[] behindAll = Behind;
            int line = Scanline * 256, shift = x * 4;
            int from = _flagShowBackground == 0 ? 256 : _flagShowBackgroundLeft == 0 ? 8 : 0;
            bool plain = _lineEmpty, extras = _lineExtra.Count > 0 && _flagShowSprites != 0;
            int end = Cycle + count;

            for (int at = Cycle; at < end; at++)
            {
                // Whole tiles in one go
                if ((at & 7) == 0 && end - at >= 8 && (unseen || (!extras && (plain || BitConverter.ToUInt64(lineFlags, at) == 0))))
                {
                    if (!unseen)
                    {
                        uint tile = at >= from ? (uint)(_tileShiftReg >> shift) : 0;
                        Span<byte> colors = bitmap.AsSpan(line + at, 8);
                        Span<bool> clears = behindAll.AsSpan(line + at, 8);

                        for (int i = 0; i < 8; i++, tile >>= 4)
                        {
                            bool none = (tile & 3) == 0;
                            colors[i] = palette[none ? 0 : (int)tile & 15];
                            clears[i] = none;
                        }
                    }

                    if (unseen) IncrementX(); // the next line reads its own first tiles
                    else NextTile();

                    at += 7;
                    if (at == 255) IncrementY();
                    continue;
                }

                if (unseen)
                {
                    if ((at & 7) == 7) IncrementX();
                    if (at == 255) IncrementY();
                    continue;
                }

                int pixel = at >= from ? (int)(_tileShiftReg >> shift) & 15 : 0;
                bool clear = (pixel & 3) == 0;
                byte color = palette[clear ? 0 : pixel];
                bool behind = clear;
                int sprite = plain ? 0 : lineFlags[at];

                if (sprite != 0)
                {
                    behind = false;
                    if (!clear && (sprite & SpriteZero) != 0) _flagSpriteZeroHit = 1;
                    if (clear || (sprite & SpriteBehind) == 0) color = _lineColor[at];
                }
                else if (extras)
                {
                    DrawExtra(at, clear, ref color, ref behind); // they are behind the others
                }

                bitmap[line + at] = color;
                behindAll[line + at] = behind;

                FetchFor(at);
            }

            Cycle = end;
        }

        // Reads the next tile, see Step
        void FetchFor(int at)
        {
            _tileShiftReg >>= 4;

            switch ((at + 1) & 7)
            {
                case 1:
                    FetchNametableByte();
                    break;
                case 3:
                    FetchAttributeTableByte();
                    break;
                case 5:
                    FetchTileBitfieldLo();
                    break;
                case 7:
                    FetchTileBitfieldHi();
                    break;
                case 0:
                    StoreTileData();
                    IncrementX();
                    if (at == 255) IncrementY();
                    break;
            }
        }

        void DrawExtra(int at, bool clear, ref byte color, ref bool behind)
        {
            foreach (ref readonly ExtraSprite sprite in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_lineExtra))
            {
                int column = at - sprite.X;
                if (column < 0 || column >= ExtraSprite.ArtSize) continue;

                int extra = ExtraPixel(sprite, column, Scanline - 1 - sprite.Y);
                if (extra < 0) continue;

                if (clear || (sprite.Flags & 0x20) == 0)
                {
                    color = (byte)extra;
                    behind = false;
                }

                return;
            }
        }

        /// <summary>
        /// Executes a single PPU step.
        /// </summary>
        public void Step()
        {
            UpdateCounters();

            // Nothing happens between the last visible line and the pre-render line
            if (Scanline >= 240 && Scanline != 261) return;

            // Cycle types
            bool renderingEnabled = (_flagShowBackground != 0) || (_flagShowSprites != 0);
            bool renderCycle = Cycle > 0 && Cycle <= 256;
            bool preFetchCycle = Cycle >= 321 && Cycle <= 336;
            bool fetchCycle = renderCycle || preFetchCycle;

            // Scanline types
            bool renderScanline = Scanline >= 0 && Scanline < 240;
            bool idleScanline = Scanline == 240;
            bool vBlankScanline = Scanline > 240;
            bool preRenderScanline = Scanline == 261;

            // nmiOccurred flag cleared on prerender scanline at cycle 1
            if (preRenderScanline && Cycle == 1)
            {
                _nmiOccurred = 0;
                _flagSpriteOverflow = 0;
                _flagSpriteZeroHit = 0;
            }

            if (Scanline == 120 && Cycle == 1)
            {
                FrameHasBackground = _flagShowBackground != 0;
                FrameHasSprites = _flagShowSprites != 0;

                for (int i = 0; i < FramePalette.Length; i++)
                {
                    FramePalette[i] = _console.PpuMemory.ReadPalette(i);
                }
            }

            // With rendering turned off the PPU outputs the backdrop colour.
            if (!renderingEnabled && renderCycle && renderScanline)
            {
                BitmapData[Scanline * 256 + (Cycle - 1)] = _memory.Read(0x3F00);
                Behind[Scanline * 256 + (Cycle - 1)] = false;
            }

            if (renderingEnabled)
            {
                // Evaluate sprites at cycle 257 of each render scanline
                if (Cycle == 257)
                {
                    if (renderScanline) EvalSprites();
                    else _numSprites = 0;

                    SpritesChanged();
                }

                if (renderCycle && renderScanline)
                {
                    Cycle--;
                    RenderPixels(1);
                    return;
                }

                // Read rendering data into internal latches and update _tileShiftReg
                // with those latches every 8 cycles
                // https://wiki.nesdev.com/w/images/d/d1/Ntsc_timing.png
                if (fetchCycle && (renderScanline || preRenderScanline))
                {
                    _tileShiftReg >>= 4;
                    switch (Cycle % 8)
                    {
                        case 1:
                            FetchNametableByte();
                            break;
                        case 3:
                            FetchAttributeTableByte();
                            break;
                        case 5:
                            FetchTileBitfieldLo();
                            break;
                        case 7:
                            FetchTileBitfieldHi();
                            break;
                        case 0:
                            StoreTileData();
                            IncrementX();
                            if (Cycle == 256) IncrementY();
                            break;
                    }

                }

                // OAMADDR is set to 0 during each of ticks 257-320 (the sprite tile loading interval) of the pre-render and visible scanlines. 
                if (Cycle > 257 && Cycle <= 320 && (preRenderScanline || renderScanline)) _oamAddr = 0;

                // Copy horizontal position data from t to v on _cycle 257 of each scanline if rendering enabled
                if (Cycle == 257 && (renderScanline || preRenderScanline)) CopyHorizPositionData();

                // Copy vertical position data from t to v repeatedly from cycle 280 to 304 (if rendering is enabled)
                if (Cycle >= 280 && Cycle <= 304 && Scanline == 261) CopyVertPositionData();
            }
        }

        /// <summary>
        /// Reads a byte from the register at the specified address.
        /// </summary>
        /// <returns>A byte read from the register at the specified address</returns>
        /// <param name="address">The address of the register to read from</param>
        public byte ReadFromRegister(ushort address)
        {
            byte data;
            switch (address)
            {
                case 0x2002:
                    data = ReadPpuStatus();
                    break;
                case 0x2004:
                    data = ReadOamData();
                    break;
                case 0x2007:
                    data = ReadPpuData();
                    break;
                default: // Write-only registers return the last value on the bus
                    data = _lastRegisterWrite;
                    break;
            }

            return data;
        }

        /// <summary>
        /// Writes a byte to the register at the specified address.
        /// </summary>
        /// <param name="address">The address of the register to write to</param>
        /// <param name="data">The byte to write to the register</param>
        public void WriteToRegister(ushort address, byte data)
        {
            _lastRegisterWrite = data;
            SpritesChanged();
            switch (address)
            {
                case 0x2000:
                    WritePpuCtrl(data);
                    break;
                case 0x2001:
                    WritePpuMask(data);
                    break;
                case 0x2003:
                    WriteOamAddr(data);
                    break;
                case 0x2004:
                    WriteOamData(data);
                    break;
                case 0x2005:
                    WritePpuScroll(data);
                    break;
                case 0x2006:
                    WritePpuAddr(data);
                    break;
                case 0x2007:
                    WritePpuData(data);
                    break;
                case 0x4014:
                    WriteOamDma(data);
                    break;
                default:
                    throw new Exception("Invalid PPU Register write to register: " + address.ToString("X4"));
            }
        }

        // $2000
        void WritePpuCtrl(byte data)
        {
            _flagBaseNametableAddr = (byte)(data & 0x3);
            _flagVRamIncrement = (byte)((data >> 2) & 1);
            _flagSpritePatternTableAddr = (byte)((data >> 3) & 1);
            _flagBgPatternTableAddr = (byte)((data >> 4) & 1);
            _flagSpriteSize = (byte)((data >> 5) & 1);
            _flagMasterSlaveSelect = (byte)((data >> 6) & 1);
            byte nmiOutput = (byte)((data >> 7) & 1);

            // Turning NMIs on during vblank triggers one straight away
            if (_nmiOutput == 0 && nmiOutput != 0 && _nmiOccurred != 0) _console.Cpu.TriggerNmi();
            _nmiOutput = nmiOutput;

            // Set values based off flags
            _baseNametableAddress = (ushort)(0x2000 + 0x400 * _flagBaseNametableAddr);
            _vRamIncrement = (_flagVRamIncrement == 0) ? 1 : 32;
            _bgPatternTableAddress = (ushort)(_flagBgPatternTableAddr == 0 ? 0x0000 : 0x1000);
            _spritePatternTableAddress = (ushort)(0x1000 * _flagSpritePatternTableAddr);

            // t: ...BA.. ........ = d: ......BA
            t = (ushort)((t & 0xF3FF) | ((data & 0x03) << 10));
        }

        // $2001
        void WritePpuMask(byte data)
        {
            _flagGreyscale = (byte)(data & 1);
            _flagShowBackgroundLeft = (byte)((data >> 1) & 1);
            _flagShowSpritesLeft = (byte)((data >> 2) & 1);
            _flagShowBackground = (byte)((data >> 3) & 1);
            _flagShowSprites = (byte)((data >> 4) & 1);
            _flagEmphasizeRed = (byte)((data >> 5) & 1);
            _flagEmphasizeGreen = (byte)((data >> 6) & 1);
            _flagEmphasizeBlue = (byte)((data >> 7) & 1);
        }

        // $4014
        void WriteOamAddr(byte data)
        {
            _oamAddr = data;
        }

        // $2004
        void WriteOamData(byte data)
        {
            _oam[_oamAddr] = data;
            if ((_oamAddr & 3) == 3) _oamX[_oamAddr >> 2] = data;
            _oamAddr++;
        }

        // $2005
        void WritePpuScroll(byte data)
        {
            if (w == 0) // First write
            {
                // t: ....... ...HGFED = d: HGFED...
                // x:              CBA = d: .....CBA
                // w:                  = 1
                t = (ushort)((t & 0xFFE0) | (data >> 3));
                x = (byte)(data & 0x07);
                w = 1;
            }
            else
            {
                // t: CBA..HG FED..... = d: HGFEDCBA
                // w:                  = 0
                t = (ushort)(t & 0xC1F);
                t |= (ushort)((data & 0x07) << 12); // CBA
                t |= (ushort)((data & 0xF8) << 2); // HG FED
                w = 0;
            }
        }

        // $2006
        void WritePpuAddr(byte data)
        {
            if (w == 0)  // First write
            {
                // t: .FEDCBA ........ = d: ..FEDCBA
                // t: X...... ........ = 0
                // w:                  = 1
                t = (ushort)((t & 0x00FF) | ((data & 0x3F) << 8));
                w = 1;
            }
            else
            {
                // t: ....... HGFEDCBA = d: HGFEDCBA
                // v                   = t
                // w:                  = 0
                t = (ushort)((t & 0xFF00) | data);
                v = t;
                w = 0;
            }
        }

        // $2007
        void WritePpuData(byte data)
        {
            _memory.Write((ushort)(v & 0x3FFF), data);
            v += (ushort)(_vRamIncrement);
        }

        // $4014
        void WriteOamDma(byte data)
        {
            ushort startAddr = (ushort)(data << 8);
            _console.CpuMemory.ReadBufWrapping(_oam, _oamAddr, startAddr, 256);
            Array.Copy(_console.CpuMemory.SpriteTag, _oamTag, 64);
            Array.Copy(_console.CpuMemory.SpriteLift, _oamLift, 64);
            _eyes = data == 2 ? _console.CpuMemory.EyeSprite : -1;
            _doorCloses = data == 2 && _console.CpuMemory.DoorCloses;

            for (int i = 0; i < 64; i++)
            {
                _oamX[i] = data == 2 && _oamAddr == 0 ? _console.CpuMemory.SpriteX[i] : _oam[(i * 4) + 3];
            }

            _extra.Clear();
            if (data == 2) _extra.AddRange(_console.CpuMemory.ExtraSprites);
            Dress?.Invoke(_extra);
            _look = data == 2 && _oamAddr == 0 && Look != null ? TakeLook() : null;

            // OAM DMA always takes at least 513 CPU cycles
            _console.Cpu.AddIdleCycles(513);

            // OAM DMA takes an extra CPU cycle if executed on an odd CPU cycle
            if (_console.Cpu.Cycles % 2 == 1) _console.Cpu.AddIdleCycles(1);
        }

        /// <summary>
        /// Another picture for the player's four sprites, from their tag, the
        /// corner and the flags, or null. And changes what is added to the
        /// table, before it is shown.
        /// </summary>
        public Func<ushort, int, int, byte, ExtraSprite?> Look { get; set; }
        public Action<List<ExtraSprite>> Dress { get; set; }

        /// <summary>The picture that is in the place of the player's sprites in the finished frame.</summary>
        public ExtraSprite? FrameLook { get; private set; }
        ExtraSprite? _look, _startLook;

        // Takes the player out of the table if there is another picture for them.
        ExtraSprite? TakeLook()
        {
            bool standing = _oam[32] < 0xEF;
            if (!standing && _oam[40] >= 0xEF) return null;

            if (Look(_oamTag[8], _oamX[8], standing ? _oam[32] : _oam[40] - 16, _oam[34]) is not ExtraSprite look) return null;

            for (int i = 8; i < 12; i++) _oam[i * 4] = 0xF8;
            if (_eyes >= 0) _oam[_eyes * 4] = 0xF8;
            _eyes = -1;
            look.Lift = _oamLift[8];
            return look;
        }

        // $2002
        byte ReadPpuStatus()
        {
            byte retVal = 0;
            retVal |= (byte)(_lastRegisterWrite & 0x1F); // Least signifigant 5 bits of last register write
            retVal |= (byte)(_flagSpriteOverflow << 5);
            retVal |= (byte)(_flagSpriteZeroHit << 6);
            retVal |= (byte)(_nmiOccurred << 7);

            // Old status of _nmiOccurred is returned then _nmiOccurred is cleared
            _nmiOccurred = 0;

            // w:                  = 0
            w = 0;

            return retVal;
        }

        // $2004
        byte ReadOamData()
        {
            return _oam[_oamAddr];
        }

        // $2007
        byte ReadPpuData()
        {
            ushort address = (ushort)(v & 0x3FFF);
            byte data = _memory.Read(address);

            // Buffered read emulation
            // https://wiki.nesdev.com/w/index.php/PPU_registers#The_PPUDATA_read_buffer_.28post-fetch.29
            if (address < 0x3F00)
            {
                byte bufferedData = _ppuDataBuffer;
                _ppuDataBuffer = data;
                data = bufferedData;
            }
            else
            {
                _ppuDataBuffer = _memory.Read((ushort)(address - 0x1000));
            }

            v += (ushort)(_vRamIncrement);
            return data;
        }
    }
}
