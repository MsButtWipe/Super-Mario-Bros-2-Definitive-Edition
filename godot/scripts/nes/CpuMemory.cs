using System;
using System.Collections.Generic;

namespace Nescafe
{
    /// <summary>A sprite with its own graphics and colors.</summary>
    public struct ExtraSprite
    {
        public int X;
        public byte Y, Tile, Flags;

        /// <summary>1 KB bank its graphics are in, or -1 for what is loaded.</summary>
        public int Bank;

        /// <summary>How much lower it really is than Y says, for views the NES screen does not reach.</summary>
        public int Lift;

        /// <summary>The player whose health this is a part of, counted from 1, and its place from the edge of their view.</summary>
        public byte Hud;

        /// <summary>Its colors from the second on, or null for its palette.</summary>
        public byte[] Colors;

        /// <summary>Leaves out every other pixel.</summary>
        public bool Faint;

        /// <summary>Not drawn if set: it only passes this on, in time with the picture.</summary>
        public object Note;

        /// <summary>What drew it, as in <see cref="CpuMemory.SpriteTag"/>, and which part of it this is.</summary>
        public ushort Tag;
        public byte Part;

        /// <summary>Its own picture instead of tiles, 32x32 colors by number, and which one it is. The first rows can be cut off.</summary>
        public byte[] Art;
        public byte Move;
        public int Cut;

        public const int ArtSize = 32;
        public readonly int Width => Art != null ? ArtSize : 8;
        public readonly int Height => Art != null ? ArtSize - Cut : 16;
    }

    /// <summary>
    /// Represents the CPU's memory and memory mapped IO.
    /// </summary>
    public sealed class CpuMemory : Memory
    {
        // First 2KB of internal ram
        readonly byte[] _internalRam = new byte[2048];
        readonly Console _console;

        /// <summary>
        /// Where the sprites in the sprite table at $0200 are across the
        /// picture. The game only has 8 bits for that; while <see
        /// cref="SpriteBase"/> is set, sprites are placed near it, so they can
        /// be to the left or right of the NES screen.
        /// </summary>
        public readonly short[] SpriteX = new short[64];
        public int? SpriteBase;

        /// <summary>The same for up and down: how much lower the sprites written now really are than the table says.</summary>
        public readonly short[] SpriteLift = new short[64];
        public int LiftNow;

        /// <summary>Moves the sprites written now by this much, for the health meter.</summary>
        public int SpriteShift;

        /// <summary>
        /// Sprites the NES has no room for: the other players when playing
        /// together. They are shown along with the sprite table.
        /// </summary>
        public readonly List<ExtraSprite> ExtraSprites = new List<ExtraSprite>();

        /// <summary>
        /// Memory the NES does not have, for the parts of a level the port adds
        /// beside the original. From $4200, where the game has nothing.
        /// </summary>
        public const ushort AddedStart = 0x4200;
        public readonly byte[] Added = new byte[0x1600];

        /// <summary>
        /// Construct a new CPU memory device.
        /// </summary>
        /// <param name="console">the console that this CPU Memory is a part of</param>
        /// <summary>
        /// The type (low byte) and state (high byte) of the SMB2 object that drew
        /// each sprite, so that a visual style can give it the right art.
        /// </summary>
        /// <summary>Called when the game asks for music or a sound: which queue, and what.</summary>
        public Action<int, byte> Asked { get; set; }

        /// <summary>
        /// For a level made in the editor: the area of the game that this one looks
        /// like, which is 16 times the level and the area. Null for the game's own.
        /// </summary>
        public int? Look { get; set; }

        /// <summary>The area whose looks are to be shown, numbered the same way.</summary>
        public int Shown => Look ?? ((Read(0x0531) * 16) + Read(0x0532));

        public ushort[] SpriteTag { get; } = new ushort[64];

        /// <summary>Object slots, one bit for each, that are drawn in grey: enemies that somebody else sent.</summary>
        public int GreySlots { get; set; }

        /// <summary>Set in the tag of their sprites.</summary>
        public const int GreyTag = 0x4000;

        private static readonly byte[] Greys = { 0x0F, 0x00, 0x10, 0x30 };

        /// <summary>The grey that is about as bright as a color of the NES.</summary>
        public static byte Grey(byte color) => (color & 15) >= 13 ? (byte)0x0F : color == 0 ? (byte)0 : Greys[(color >> 4) & 3];

        /// <summary>
        /// The eyes of the player are a sprite of their own, in any place of the
        /// sprite table (-1 if there is none). They belong right to the rest of
        /// the player: something in between would be seen through them.
        /// </summary>
        public int EyeSprite { get; set; } = -1;

        /// <summary>Whether the game is drawing the player now, so another sprite must be the eyes.</summary>
        public bool DrawingPlayer { get; set; }

        /// <summary>Whether the door the player went through is closing in front of them.</summary>
        public bool DoorCloses { get; private set; }

        public static bool IsDoor(int tag) => (tag & 0xBF) == 0x3C;

        /// <summary>
        /// The tag of the player's own sprites (8 to 11): the highest bit is set,
        /// then the pose (4 bits), holding something, small, and the character.
        /// </summary>
        public ushort PlayerTag()
        {
            return (ushort)(0x8000 | (_internalRam[0xC7] & 15) | (_internalRam[0x9C] != 0 ? 0x10 : 0)
                | (_internalRam[0x6F6] != 0 ? 0x20 : 0) | ((_internalRam[0x8F] & 3) << 6));
        }

        public CpuMemory(Console console)
        {
            _console = console;
        }

        /// <summary>
        /// Resets this CPU Memory to its startup state
        /// </summary>
        public void Reset()
        {
            Array.Clear(_internalRam, 0, _internalRam.Length);
            Array.Clear(SpriteX, 0, SpriteX.Length);
            Array.Clear(SpriteTag, 0, SpriteTag.Length);
            GreySlots = 0;
            Array.Clear(SpriteLift, 0, SpriteLift.Length);
            SpriteBase = null;
            LiftNow = 0;
            SpriteShift = 0;
            EyeSprite = -1;
            DrawingPlayer = false;
            DoorCloses = false;
            ExtraSprites.Clear();
        }

        /// <summary>Whether something was written, or read from what is not only memory, since this was last cleared.</summary>
        public bool Touched;

        // Return the index in internalRam of the address (handle mirroring)
        ushort HandleInternalRamMirror(ushort address)
        {
            return (ushort)(address % 0x800);
        }

        // Handles mirroring of PPU register addresses
        ushort GetPpuRegisterFromAddress(ushort address)
        {
            // Special case for OAMDMA ($4014) which is not alongside the other registers
            if (address == 0x4014) return address;
            else return (ushort)(0x2000 + ((address - 0x2000) % 8));
        }

        void WritePpuRegister(ushort address, byte data)
        {
            _console.CatchUp();
            _console.Ppu.WriteToRegister(GetPpuRegisterFromAddress(address), data);
        }

        byte ReadPpuRegister(ushort address)
        {
            _console.CatchUp();
            return _console.Ppu.ReadFromRegister(GetPpuRegisterFromAddress(address));
        }

        byte ReadApuIoRegister(ushort address)
        {
            byte data;
            switch(address)
            {
                case 0x4015: // APU status
                    data = _console.Apu.ReadStatus();
                    break;
                case 0x4016: // Controller 1
                    data = _console.Controller.ReadControllerOutput();
                    break;
                default: // Unimplemented register
                    data = 0;
                    break;
            }
            return data;
        }

        void WriteApuIoRegister(ushort address, byte data)
        {
            switch(address)
            {
                case 0x4016: // Controller 1
                    _console.Controller.WriteControllerInput(data);
                    break;
                default:
                    if (address >= 0x4000 && address <= 0x4017)
                    {
                        _console.Apu.WriteRegister(address, data);
                    }
                    break;            
            }
        }

        /// <summary>
        /// Read a byte of memory from the specified address.
        /// </summary>
        /// <returns>the byte read</returns>
        /// <param name="address">the address to read from</param>
        public override byte Read(ushort address)
        {
            byte data;
            if (address < 0x2000) // Internal CPU RAM 
            {
                data = _internalRam[address & 0x7FF];
            }
            else if (address >= 0x8000) // Program ROM, the most common after that
            {
                data = _console.Mapper.ReadProgram(address);
            }
            else if (address <= 0x3FFF) // PPU Registers
            {
                Touched = true;
                data = ReadPpuRegister(address);
            }
            else if (address <= 0x4017) // Apu and IO Registers
            {
                Touched = true;
                data = ReadApuIoRegister(address);
            }
            else if (address <= 0x401F) // Disabled on a retail NES
            {
                data = 0;
            }
            else if (address >= AddedStart && address < AddedStart + Added.Length)
            {
                data = Added[address - AddedStart];
            }
            else if (address >= 0x4020) // Handled by mapper (PRG rom, CHR rom/ram etc.)
            {
                data = _console.Mapper.Read(address);
            }
            else // Invalid Read
            {
                throw new Exception("Invalid CPU read at address " + address.ToString("X4"));
            }

            return data;
        }

        /// <summary>
        /// Write a byte of memory to the specified address.
        /// </summary>
        /// <param name="address">the address to write to</param>
        /// <param name="data">the byte to write to the specified address</param>
        public override void Write(ushort address, byte data)
        {
            Touched = true;

            if (address < 0x2000) // Internal CPU RAM
            {
                ushort addressIndex = HandleInternalRamMirror(address);
                _internalRam[addressIndex] = data;

                if (addressIndex >= 0x600 && addressIndex <= 0x605)
                {
                    Asked?.Invoke(addressIndex - 0x600, data);
                }

                if ((addressIndex & 0x703) == 0x201)
                {
                    // Which object the game is working on ($12 is its slot)
                    var slot = _internalRam[0x12];
                    var sprite = (addressIndex & 0xFF) >> 2;
                    SpriteTag[sprite] =
                        sprite is >= 8 and < 12 ? PlayerTag() :
                        slot < 9 ? (ushort)(_internalRam[0x90 + slot] | (_internalRam[0x51 + slot] << 8) | ((GreySlots >> slot & 1) * GreyTag)) : (ushort)0;

                    if (sprite is < 8 or >= 12)
                    {
                        if (DrawingPlayer) EyeSprite = sprite;
                        else if (EyeSprite == sprite) EyeSprite = -1;

                        // From then on the game puts the door before the player in the table.
                        if (!DrawingPlayer && IsDoor(SpriteTag[sprite])) DoorCloses = _internalRam[0x4BD] >= 0x19;
                    }
                }

                if ((addressIndex & 0x703) == 0x200)
                {
                    SpriteLift[(addressIndex & 0xFF) >> 2] = (short)LiftNow;
                }

                if ((addressIndex & 0x703) == 0x203)
                {
                    SpriteX[(addressIndex & 0xFF) >> 2] =
                        SpriteBase is int x ? (short)(x + (sbyte)(data - x)) : (short)(data + SpriteShift);
                }
            }
            else if (address <= 0x3FFF || address == 0x4014) // PPU Registers
            {
                WritePpuRegister(address, data);
            }
            else if (address <= 0x4017) // APU / IO 
            {
                WriteApuIoRegister(address, data);
            }
            else if (address <= 0x401F) // Disabled on a retail NES
            {

            }
            else if (address >= AddedStart && address < AddedStart + Added.Length)
            {
                Added[address - AddedStart] = data;
            }
            else if (address >= 0x4020)
            {
                if (address >= 0x8000) _console.CatchUp(); // what follows may have other graphics
                _console.Mapper.Write(address, data);
                if (address >= 0x8000) _console.MapperChanged();
            }
            else // Invalid Write
            {
                throw new Exception("Invalid CPU write to address " + address.ToString("X4"));
            }
        }
    }
}
