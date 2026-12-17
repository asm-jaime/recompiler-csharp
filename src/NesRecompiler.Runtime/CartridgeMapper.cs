namespace NesRecompiler.Runtime;

internal abstract class CartridgeMapper(NromCartridge cartridge)
{
    protected NromCartridge Cartridge { get; } = cartridge;
    protected int CharacterMask { get; } = cartridge.CharacterRom.Length switch
    {
        0 => Math.Max(8192, cartridge.CharacterRamSize) - 1,
        var size => size - 1
    };

    protected int ReverseSix(int value) =>
        ((value & 1) << 5) | ((value & 2) << 3) | ((value & 4) << 1) |
        ((value & 8) >> 1) | ((value & 16) >> 3) | ((value & 32) >> 5);

    public virtual bool Vertical => Cartridge.VerticalMirroring;
    public virtual int? SingleScreen => null;
    public virtual int? NamePage(int quadrant) => null;
    public virtual bool RamEnabled => true;
    public virtual bool RamWritable => RamEnabled;
    public virtual int RamBank => 0;
    public virtual int? LowProgramBank => null;
    public virtual int? LowProgramOffset(ushort address)
    {
        if (address is >= 0x6000 and < 0x8000 && LowProgramBank is int bank)
        {
            return ((bank << 13) | (address & 8191)) % Cartridge.ProgramRom.Length;
        }
        return null;
    }

    public virtual void SoftReset() { }
    public virtual void BeforeProgramRead(ushort address) { }
    public virtual void ProgramRead(ushort address, byte value) { }
    public virtual bool MapsProgram(ushort address) => true;
    public virtual byte ReadHigh(ushort address, byte openBus) => openBus;
    public abstract int ProgramOffset(ushort address);
    public virtual int CharacterOffset(int address) => address;
    public virtual void DriveA12(bool high) { }
    public virtual bool Interrupt => false;
    public virtual void ClockCpu() { }
    public virtual void LineRendered(int line) { }
    public virtual bool WriteLow(ushort address, byte value) => false;
    public virtual byte? ReadLow(ushort address) => null;
    public virtual byte? ReadLow(ushort address, byte openBus) => ReadLow(address);
    public abstract void Write(ushort address, byte value, long cycle);

    public static IReadOnlySet<int> Ported { get; } = new HashSet<int>
    {
        157, 158, 210, 256, 281, 355, 520, 558,
        268, 291, 432, 512,
        14, 121, 126, 208, 217, 219,
        12, 114, 119, 123, 134, 169, 182, 189, 191, 192, 195, 197, 198, 199, 245, 248, 249, 250, 251, 263,
        42, 43, 67, 91, 105, 117, 142, 155, 253,
        36, 132, 143, 147, 172, 173,
        213, 214, 220, 229, 230, 233, 242, 244, 246, 338,
        9, 13, 38, 72, 77, 78, 89, 96, 107, 108, 144, 148, 149, 167, 168, 170, 171, 175, 177, 180, 186, 188, 190, 193,
        51, 53, 59, 63, 235, 236, 260, 261, 265, 283, 285, 286, 287, 288, 289, 290, 300, 314, 331, 348, 366,
        104, 521,
        5, 6, 10, 64, 68, 74, 83, 116, 118, 156, 162, 164, 185, 187, 215,
        15, 37, 44, 45, 47, 49, 52, 58, 66, 70, 79, 113, 115, 137, 138, 139, 141, 146, 152, 163, 176, 203, 205, 212, 225, 227, 241, 243, 255,
        34, 41, 46, 57, 61, 62, 87, 93, 133, 140, 150, 184, 200, 201, 202, 204, 226, 228, 231, 232, 240,
        60, 112, 178, 216, 221, 234,
        16, 18, 19, 21, 22, 23, 24, 25, 26, 32, 33, 48, 65, 69, 75, 76, 80, 82, 85, 88, 90, 95, 153, 154, 159, 206, 207, 209, 211
    };

    public static CartridgeMapper? Create(NromCartridge cartridge) => cartridge.MapperNumber switch
    {
        0 => null,
        1 => new Mmc1(cartridge),
        4 => new Mmc3(cartridge),
        5 => new Mmc5(cartridge),
        6 => new FrontFareast(cartridge),
        10 => new Mmc4(cartridge),
        64 => new Rambo1(cartridge),
        68 => new Sunsoft4(cartridge),
        74 => new Mapper074(cartridge),
        83 => new Mapper083(cartridge),
        116 => new Mapper116(cartridge),
        118 => new TxSrom(cartridge),
        156 => new DaouInfosys(cartridge),
        162 or 164 => new WaixingProgram(cartridge),
        185 => new CnromProtect(cartridge),
        187 => new Mapper187(cartridge),
        215 => new Mapper215(cartridge),
        2 or 3 or 7 or 11 or 71 => new DiscreteMapper(cartridge),
        15 => new Mapper015(cartridge),
        37 => new Mapper037(cartridge),
        44 => new Mapper044(cartridge),
        45 => new Mapper045(cartridge),
        47 => new Mapper047(cartridge),
        49 => new Mapper049(cartridge),
        52 => new Mapper052(cartridge),
        115 => new Mapper115(cartridge),
        205 => new Mapper205(cartridge),
        58 => new Mapper058(cartridge),
        66 => new Mapper066(cartridge),
        70 or 152 => new Mapper070(cartridge),
        79 or 113 or 146 => new Mapper079(cartridge),
        163 => new Nanjing(cartridge),
        176 => new Fk23c(cartridge),
        137 or 138 or 139 or 141 => new Sachen8259(cartridge),
        203 => new Mapper203(cartridge),
        212 => new Mapper212(cartridge),
        225 or 255 => new Mapper225(cartridge),
        227 => new Mapper227(cartridge),
        241 => new Mapper241(cartridge),
        150 or 243 => new Sachen150(cartridge),
        34 => new Mapper034(cartridge),
        41 => new Caltron41(cartridge),
        46 => new ColorDreams46(cartridge),
        57 => new Mapper057(cartridge),
        61 or 62 or 200 or 201 or 202 or 204 or 228 or 231 => new AddressLatch(cartridge),
        87 or 140 or 184 => new JalecoLatch(cartridge),
        93 => new Sunsoft93(cartridge),
        133 => new Sachen133(cartridge),
        226 => new Mapper226(cartridge),
        232 => new Mapper232(cartridge),
        240 => new Mapper240(cartridge),
        178 => new Waixing178(cartridge),
        112 => new Mapper112(cartridge),
        221 => new Mapper221(cartridge),
        234 => new Mapper234(cartridge),
        216 => new Mapper216(cartridge),
        60 => new Mapper060(cartridge),
        19 => new Namco163(cartridge),
        76 or 88 or 95 or 154 or 206 => new Namco108(cartridge),
        16 or 153 or 159 => new BandaiFcg(cartridge),
        33 => new TaitoTc0190(cartridge),
        48 => new TaitoTc0690(cartridge),
        80 or 207 => new TaitoX1005(cartridge),
        82 => new TaitoX1017(cartridge),
        18 => new JalecoSs88006(cartridge),
        21 or 22 or 23 or 25 => new Vrc2And4(cartridge),
        75 => new Vrc1(cartridge),
        24 or 26 => new Vrc6(cartridge),
        85 => new Vrc7(cartridge),
        90 or 209 or 211 => new JyCompany(cartridge),
        69 => new SunsoftFme7(cartridge),
        32 => new IremG101(cartridge),
        65 => new IremH3001(cartridge),
        104 => new GoldenFive(cartridge),
        521 => new DreamTech(cartridge),
        59 => new D1038(cartridge),
        235 => new Bmc235(cartridge),
        265 => new T262(cartridge),
        286 => new Bs5(cartridge),
        236 => new Bmc236(cartridge),
        63 => new Bmc63(cartridge),
        261 or 288 or 290 or 300 => new CollectionLatch(cartridge),
        51 => new Bmc51(cartridge),
        53 => new Supervision(cartridge),
        283 => new Gs2004(cartridge),
        285 => new A65As(cartridge),
        289 => new Bmc289(cartridge),
        314 => new Bmc314(cartridge),
        331 => new Bmc331(cartridge),
        260 => new HpMulticart(cartridge),
        287 => new Bmc287(cartridge),
        348 => new Bmc348(cartridge),
        366 => new Gn45(cartridge),
        9 => new Mmc4(cartridge),
        13 or 77 or 78 or 89 or 107 or 144 or 148 or 149 or 171 or 177 or 180 or 190 => new DataLatch(cartridge),
        38 => new Pci556(cartridge),
        72 => new JalecoJf17(cartridge),
        96 => new OekaKids(cartridge),
        108 => new Bb(cartridge),
        167 => new Subor167(cartridge),
        168 => new Racermate(cartridge),
        170 => new Mapper170(cartridge),
        175 => new Kaiser7022(cartridge),
        186 => new StudyBox(cartridge),
        188 => new BandaiKaraoke(cartridge),
        193 => new NtdecTc112(cartridge),
        213 or 214 or 229 or 338 => new CollectionAddress(cartridge),
        220 => new Kaiser7057(cartridge),
        230 => new Mapper230(cartridge),
        233 => new Mapper226(cartridge),
        242 => new Waixing242(cartridge),
        244 => new Mapper244(cartridge),
        246 => new Mapper246(cartridge),
        36 or 132 or 147 or 172 or 173 => new TxcBoard(cartridge),
        143 => new Sachen143(cartridge),
        42 => new Mapper042(cartridge),
        43 => new Mapper043(cartridge),
        67 => new Sunsoft3(cartridge),
        91 => new Mapper091(cartridge),
        105 or 155 => new Mmc1(cartridge),
        117 => new Mapper117(cartridge),
        142 => new Kaiser202(cartridge),
        253 => new Waixing253(cartridge),
        12 => new Mapper012(cartridge),
        114 or 123 or 182 => new ScrambledMmc3(cartridge),
        119 or 191 or 192 or 195 => new Mapper074(cartridge),
        134 => new Mapper134(cartridge),
        189 => new Mapper189(cartridge),
        197 => new Mapper197(cartridge),
        198 => new Mapper198(cartridge),
        199 => new Mapper199(cartridge),
        245 => new Mapper245(cartridge),
        249 => new Mapper249(cartridge),
        250 => new Mapper250(cartridge),
        263 => new Mapper263(cartridge),
        248 => new Mapper115(cartridge),
        251 => new Mapper045(cartridge),
        169 => new Mapper015(cartridge),
        14 => new Mapper014(cartridge),
        121 => new Mapper121(cartridge),
        126 => new Mapper126(cartridge),
        208 => new Mapper208(cartridge),
        217 => new Mapper217(cartridge),
        219 => new Mapper219(cartridge),
        268 => new Coolboy(cartridge),
        291 => new Mapper291(cartridge),
        432 => new Realtec432(cartridge),
        512 => new Sachen512(cartridge),
        157 => new BandaiFcg(cartridge),
        158 => new Rambo1(cartridge),
        210 => new Namco210(cartridge),
        256 => new OneBus(cartridge),
        281 => new JyCompany(cartridge),
        355 => new Block355(cartridge),
        520 => new Vrc2And4(cartridge),
        558 => new Yc0309(cartridge),
        _ => throw new NotSupportedException($"Unsupported iNES mapper {cartridge.MapperNumber}.")
    };
}

internal sealed class DiscreteMapper(NromCartridge cartridge) : CartridgeMapper(cartridge)
{
    private byte selection;
    private int? camericaPage;

    public override int? SingleScreen => Cartridge.MapperNumber switch
    {
        7 => (selection >> 4) & 1,
        71 => camericaPage,
        _ => null
    };

    public override int ProgramOffset(ushort address)
    {
        var mask = Cartridge.ProgramRom.Length - 1;
        return Cartridge.MapperNumber switch
        {
            2 or 71 when address >= 0xC000 => (mask & ~0x3FFF) | (address & 0x3FFF),
            2 or 71 => ((selection << 14) | (address & 0x3FFF)) & mask,
            7 => (((selection & 15) << 15) | (address & 0x7FFF)) & mask,
            11 => (((selection & 3) << 15) | (address & 0x7FFF)) & mask,
            _ => address & mask
        };
    }

    public override int CharacterOffset(int address) => Cartridge.MapperNumber switch
    {
        3 => ((selection << 13) | address) & CharacterMask,
        11 => (((selection >> 4) << 13) | address) & CharacterMask,
        _ => address
    };

    public override void Write(ushort address, byte value, long cycle)
    {
        if (Cartridge.MapperNumber == 71 && address < 0xC000)
        {
            if (Cartridge.Submapper == 1 || address == 0x9000)
            {
                camericaPage = 1 - ((value >> 4) & 1);
            }
            return;
        }
        if (Cartridge.Submapper == 2 || (Cartridge.Submapper == 0 && Cartridge.MapperNumber is 2 or 3 or 11))
        {
            value &= Cartridge.ProgramRom.Span[ProgramOffset(address)];
        }
        selection = value;
    }
}
