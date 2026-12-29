using KnxHelden.SHES.Models.Attributes;
using System.ComponentModel.DataAnnotations;

namespace KnxHelden.SHES.Models.Enumerations
{
    // Persisted in Devices.BusType. Values 3 (Shelly) and 4 (Squeezebox) are retired.
    public enum BusType
    {
        [Display(Name = "Unbekannt")]
        [BusTypeInfo("\uF29C")]
        Unknown = 0,

        [Display(Name = "KNX")]
        [BusTypeInfo("\uE802")]
        Knx = 1,

        [Display(Name = "MQTT")]
        [BusTypeInfo("\uE803")]
        Mqtt = 2,

        [Display(Name = "Zigbee")]
        [BusTypeInfo("\uF29C")]
        Zigbee = 10,

        [Display(Name = "Z-Wave")]
        [BusTypeInfo("\uE806")]
        ZWave = 7,

        [Display(Name = "Modbus")]
        [BusTypeInfo("\uF29C")]
        Modbus = 11,

        [Display(Name = "DALI")]
        [BusTypeInfo("\uE80A")]
        Dali = 8,

        [Display(Name = "EnOcean")]
        [BusTypeInfo("\uF29C")]
        EnOcean = 12,

        [Display(Name = "Homematic IP")]
        [BusTypeInfo("\uE801")]
        HomematicIp = 5,

        [Display(Name = "Bluetooth")]
        [BusTypeInfo("\uF29C")]
        Bluetooth = 13,

        [Display(Name = "1-Wire")]
        [BusTypeInfo("\uE80B")]
        OneWire = 6,

        [Display(Name = "IP")]
        [BusTypeInfo("\uE804")]
        Ip = 9,

        [Display(Name = "Sonstiges")]
        [BusTypeInfo("\uF29C")]
        Other = 14
    }
}
