using KnxHelden.SHES.Models.Entities.Knx;
﻿using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace KnxHelden.SHES.Models.Validations
{
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
    public sealed class KnxPhysicalAddressAttribute : ValidationAttribute
    {
        public override bool IsValid(object value) =>
            value is string input && KnxIndividualAddress.TryParse(input, out _);

        public override string FormatErrorMessage(string name)
        {
            return $"{name} muss im Format X.X.X sein, wobei Area und Line zwischen 0 und 15, und Address zwischen 0 und 255 liegen.";
        }
    }
}
