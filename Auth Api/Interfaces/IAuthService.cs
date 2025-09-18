using Auth_Api.Dtos;
using System.Threading.Tasks;

namespace Auth_Api.Interfaces
{
    public interface IAuthService
    {
        Task<ApiResponse<string>> RegisterAsync(RegisterDto dto);
        Task<ApiResponse<object>> LoginAsync(LoginDto dto);
        Task<ApiResponse<string>> ResendOtpAsync(string email);
     
    }
}
