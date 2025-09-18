using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Auth_Api.Models
{
    public class Credential
    {

        [Key] 
        [ForeignKey("User")]
        public int UserId { get; set; }

        public string Role { get; set; } = "User";

        [Required]
        public string PasswordHash { get; set; }


        public string? RefreshToken { get; set; }
        public DateTime? RefreshTokenExpiry { get; set; }


    
        public string? Otp { get; set; }
        public DateTime? OtpExpiry { get; set; }
        public bool IsOtpVerified { get; set; } = false;


        public virtual User User { get; set; }
    }
}
