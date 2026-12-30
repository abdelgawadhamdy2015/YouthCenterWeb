using YouthCenterWeb.Models;
using YouthCenterWeb.YouthCenterWeb.Domain.Entities;

namespace YouthCenterWeb.Data.DTOs
{
    public class YouthCenterDto
    {
        public int Id { get; set; }

        public string NameAr { get; set; } = string.Empty;

        public string Phone { get; set; } = string.Empty;
        public string NameEn { get; set; } = string.Empty;

        public double? Latitude { get; set; }

        public double? Longitude { get; set; }
        public string? Address { get; set; }

        public string? City { get; set; }

        public string Email { get; set; } = string.Empty;

        public string? Description { get; set; }

        public List<int> ActivitiesIds { get; set; } = new List<int>();
        public List<string> ActivitiesNames { get; set; } = new List<string>();

        public List<Activity>? Activities { get; set; }

        public bool IsActive { get; set; } = true;

        public PaymentMode PaymentMode { get; set; } = PaymentMode.Cash;
    }
}