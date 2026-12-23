using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace KnxHelden.SHES.Models.Enumerations
{
    public enum DeviceType
    {
        [Display(Name = "Unbekannt")]
        Unknown = 0,

        [Display(Name = "Schaltaktor")]
        SwitchingActuator = 1,

        [Display(Name = "Dimmaktor")]
        DimmingActuator = 2,

        [Display(Name = "Jalousieaktor")]
        BlindActuator = 3,

        [Display(Name = "Heizungsaktor")]
        HeatingActuator = 4,

        [Display(Name = "Analogaktor")]
        AnalogActuator = 5,

        [Display(Name = "Binäreingang")]
        BinaryInput = 6,

        [Display(Name = "Sonstiger Aktor")]
        OtherActor = 7,

        [Display(Name = "Schalter / Taster")]
        Switch = 8,

        [Display(Name = "Bewegungs- / Präsenzmelder")]
        MotionDetector = 9,

        [Display(Name = "Sonstiger Sensor")]
        OtherSensor = 10,

        [Display(Name = "Visualisierung")]
        Visualization = 11,

        [Display(Name = "Spannungsversorgung")]
        PowerSupply = 12,

        [Display(Name = "Linien- / Bereichskoppler")]
        LineAreaCoupler = 13,

        [Display(Name = "IP-Router")]
        IpRouter = 14,

        [Display(Name = "IP-Schnittstelle")]
        IpInterface = 15,

        [Display(Name = "DALI-Gateway")]
        DaliGateway = 16,

        [Display(Name = "Sonstiges Gateway")]
        OtherGateway = 17,

        [Display(Name = "Wetterstation")]
        WeatherStation = 18,

        [Display(Name = "Raumtemperaturregler")]
        RoomTemperatureController = 19,

        [Display(Name = "Logikmodul")]
        LogicModule = 20,

        [Display(Name = "Multifunktionsaktor")]
        MultifunctionActuator = 21,

        [Display(Name = "LED-Controller")]
        LedController = 22,

        [Display(Name = "Rauchwarnmelder")]
        SmokeAlarm = 23,
    }
}
