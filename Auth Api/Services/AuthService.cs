using Auth_Api.Data;
using Auth_Api.Dtos;
using Auth_Api.Interfaces;
using Auth_Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace Auth_Api.Services
{
    public class AuthService : IAuthService
    {
        private readonly AppDbContext _db;
        private readonly IConfiguration _config;
        private readonly IEmailService _emailService;

        public AuthService(AppDbContext db, IConfiguration config, IEmailService emailService)
        {
            _db = db;
            _config = config;
            _emailService = emailService;
        }

        public async Task<ApiResponse<string>> RegisterAsync(RegisterDto dto)
        {
            var email = dto.Email.Trim();
            var fullName = dto.FullName.Trim();
            var password = dto.Password.Trim();

            if (await _db.Users.AnyAsync(u => u.Email == email))
                return ApiResponse<string>.Fail("Email already registered.");

            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                var user = new User
                {
                    FullName = fullName,
                    Email = email,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };

                var otp = GenerateOtp();

                var cred = new Credential
                {
                    User = user,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
                    IsOtpVerified = false,
                    Otp = otp,
                    OtpExpiry = DateTime.UtcNow.AddMinutes(5),
                    Role = "User" // default role if not provided
                };

                _db.Users.Add(user);
                _db.Credentials.Add(cred);
                await _db.SaveChangesAsync();

                await _emailService.SendEmailAsync(
                    user.Email,
                    "Your OTP Code",
                    $"Hello {user.FullName},<br/>Your OTP code is <b>{otp}</b>. It is valid for 5 minutes."
                );

                await transaction.CommitAsync();
                return ApiResponse<string>.Ok(null, "Registered successfully. Please check your email for OTP.");
            }
            catch
            {
                await transaction.RollbackAsync();
                return ApiResponse<string>.Fail("Registration failed. Please try again.");
            }
        }

        public async Task<ApiResponse<object>> LoginAsync(LoginDto dto)
        {
            var email = dto.Email.Trim();
            var password = dto.Password.Trim();
            var otpInput = dto.Otp?.Trim();

            var cred = await _db.Credentials.Include(c => c.User)
                .FirstOrDefaultAsync(c => c.User.Email == email);

            if (cred == null || cred.User == null || !BCrypt.Net.BCrypt.Verify(password, cred.PasswordHash))
                return ApiResponse<object>.Fail("Invalid credentials.");

            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                if (!cred.IsOtpVerified)
                {
                    if (string.IsNullOrWhiteSpace(otpInput))
                        return ApiResponse<object>.Fail("OTP required. Please check your email.");

                    if (cred.Otp != otpInput || cred.OtpExpiry < DateTime.UtcNow)
                        return ApiResponse<object>.Fail("Invalid or expired OTP.");

                    cred.IsOtpVerified = true;
                    cred.Otp = null;
                    cred.OtpExpiry = null;
                    _db.Credentials.Update(cred);
                    await _db.SaveChangesAsync();
                }

                var accessExpiryMinutes = int.Parse(_config["Jwt:AccessTokenMinutes"] ?? "15");
                var refreshExpiryDays = int.Parse(_config["Jwt:RefreshTokenDays"] ?? "7");

                var accessToken = GenerateJwtToken(cred.User, cred.Role, accessExpiryMinutes);
                var refreshToken = GenerateRefreshToken();

                cred.RefreshToken = refreshToken;
                cred.RefreshTokenExpiry = DateTime.UtcNow.AddDays(refreshExpiryDays);
                _db.Credentials.Update(cred);
                await _db.SaveChangesAsync();

                await transaction.CommitAsync();

                var tokenResponse = new TokenResponseDto
                {
                    AccessToken = accessToken,
                    RefreshToken = refreshToken,
                    AccessTokenExpiry = DateTime.UtcNow.AddMinutes(accessExpiryMinutes),
                    RefreshTokenExpiry = cred.RefreshTokenExpiry.Value,
                    FullName = cred.User.FullName,
                    Role = cred.Role
                };

                return ApiResponse<object>.Ok(tokenResponse, "Login successful.");
            }
            catch
            {
                await transaction.RollbackAsync();
                return ApiResponse<object>.Fail("Login failed. Please try again.");
            }
        }

        public async Task<ApiResponse<string>> ResendOtpAsync(string emailInput)
        {
            var email = emailInput.Trim();

            var cred = await _db.Credentials.Include(c => c.User)
                .FirstOrDefaultAsync(c => c.User.Email == email);

            if (cred == null) return ApiResponse<string>.Fail("User not found.");

            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                if (cred.IsOtpVerified)
                    return ApiResponse<string>.Fail("OTP already verified. No need to resend.");

                cred.Otp = GenerateOtp();
                cred.OtpExpiry = DateTime.UtcNow.AddMinutes(5);
                _db.Credentials.Update(cred);
                await _db.SaveChangesAsync();

                await _emailService.SendEmailAsync(
                    cred.User.Email,
                    "Your OTP Code",
                    $"Hello {cred.User.FullName},<br/>Your new OTP code is <b>{cred.Otp}</b>. It is valid for 5 minutes."
                );

                await transaction.CommitAsync();
                return ApiResponse<string>.Ok(null, "OTP resent successfully.");
            }
            catch
            {
                await transaction.RollbackAsync();
                return ApiResponse<string>.Fail("Failed to resend OTP. Please try again.");
            }
        }

        private string GenerateOtp(int length = 6)
        {
            var rng = RandomNumberGenerator.Create();
            var bytes = new byte[length];
            rng.GetBytes(bytes);
            var digits = bytes.Select(b => (b % 10).ToString()).ToArray();
            return string.Join("", digits).Substring(0, length);
        }

        private string GenerateRefreshToken()
        {
            var randomNumber = new byte[64];
            using var rng = RandomNumberGenerator.Create();
            rng.GetBytes(randomNumber);
            return Convert.ToBase64String(randomNumber);
        }

        private string GenerateJwtToken(User user, string role, int expiryMinutes)
        {
            var key = Encoding.UTF8.GetBytes(_config["Jwt:Key"]);
            var tokenHandler = new JwtSecurityTokenHandler();
            var tokenDescriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                    new Claim(ClaimTypes.Email, user.Email),
                    new Claim(ClaimTypes.Name, user.FullName),
                    new Claim(ClaimTypes.Role, role ?? "User")
                }),
                Expires = DateTime.UtcNow.AddMinutes(expiryMinutes),
                SigningCredentials = new SigningCredentials(
                    new SymmetricSecurityKey(key),
                    SecurityAlgorithms.HmacSha256Signature
                ),
                Issuer = _config["Jwt:Issuer"],
                Audience = _config["Jwt:Audience"]
            };
            var token = tokenHandler.CreateToken(tokenDescriptor);
            return tokenHandler.WriteToken(token);
        }
    }
}
