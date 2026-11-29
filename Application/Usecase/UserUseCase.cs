using Application.DTO;
using Application.DTO.Generals;
using Application.DTO.Models;
using Application.General;
using Application.Interface.IInfrastructure;
using Application.Interface.IUsecase;
using Application.Interfaces;
using CacheHandler.Events;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Wordprocessing;
using Domain.Entity;
using MediatR;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using Microsoft.Identity.Client.Kerberos;
using Microsoft.IdentityModel.Tokens;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Drawing;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection.Metadata;
using System.Runtime.ConstrainedExecution;
using System.Text;
using System.Threading.Tasks;

namespace Application.Usecase
{

    #region NewUser
    public class NewUserUseCase : INewUserUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;

        public NewUserUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(NewUserRequest message,
            IOutPutPort<GenericResponse<NewUserResponse>> outputPort)
        {
            UserTBL user = new UserTBL
            {
                UUID = message.UUID,
                Email = message.Email,
                Firstname = message.Firstname,
                NationalCode = message.NationalCode,
                PhoneNumber = message.PhoneNumber,
                Type = UserTBL.MapRoleToType(message.Role),
                Explain = message.Role,
                Status = MainEntity_Status.USER_ACTIVE
            };
            user = await _commonMethods.NewUser(user);
            if (user.AddIP(message.GeneralHeaders.RequestedIP))
            {
                _db.Update(user);
                _db.SaveChanges();
            }

            outputPort.Handle(new GenericResponse<NewUserResponse>(new NewUserResponse
            {
                Message = "ok",
                Status = 200,
                Data = new DTO.Models.JWTTokenJSON
                {
                    Token = Statics.GenerateJWTUser(user)
                }
            }));

        }
    }
    #endregion

    #region LoginUserPanel
    public class LoginUserPanelUseCase : ILoginUserPanelUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;

        public LoginUserPanelUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(LoginUserPanelRequest message,
            IOutPutPort<GenericResponse<LoginUserPanelResponse>> outputPort)
        {
            if (_db.UserTBLs.Any(e => e.Email == message.Username || e.Username == message.Username || e.NationalCode == message.Username))
            {
                var user = _db.UserTBLs.Where(e => e.Email == message.Username || e.Username == message.Username || e.NationalCode == message.Username || e.PhoneNumber == message.Username).First();
                var verify = _commonMethods.VerifyPasswordHash(message.Password, user.PasswordHash, user.PasswordSalt);
                if (verify)
                {
                    string token = Statics.GenerateJWTLoginVC2(user, message.GeneralHeaders);
                    user.AddIP(message.GeneralHeaders.RequestedIP);
                    user.AddGuid(Guid.NewGuid());
                    outputPort.Handle(new GenericResponse<LoginUserPanelResponse>(new LoginUserPanelResponse
                    {
                        Message = "ok",
                        Status = 200,
                        Data = new DTO.Models.JWTTokenJSON
                        {
                            Token = token
                        }
                    }));
                    var hashed = _commonMethods.HashToken(token);
                    _db.UserRevokeTokenTBL.Add(new UserRevokeTokenTBL
                    {
                        IDUserTBL = user.ID,
                        IsRevoked = false,
                        TokenHash = hashed,
                        Token = token,
                        Status = MainEntity_Status.Enabled,
                        Type = MainEntity_Types.Normal,
                        Explain = "login"
                    });
                    _db.SaveChanges();
                    return;
                }
            }
            outputPort.Handle(new GenericResponse<LoginUserPanelResponse>(new LoginUserPanelResponse
            {
                Message = "کاربر یافت نشد در صورت لزوم میتوانید <a href='https://vc2.hekmateislami.com/signup'>ثبت نام</a> کنید",
                Status = 400,
                Data = new DTO.Models.JWTTokenJSON
                {
                    Token = null
                }
            }));


        }
    }
    #endregion

    #region VerifyToken
    public class VerifyTokenUseCase : IVerifyTokenUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IConfiguration _configuration;

        public VerifyTokenUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _configuration = configuration;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(VerifyTokenRequest message,
            IOutPutPort<GenericResponse<VerifyTokenResponse>> outputPort)
        {
            try
            {
                string token = message.GeneralHeaders.JWTUserToken;

                // 1. بررسی وجود توکن
                if (string.IsNullOrEmpty(token))
                {
                    outputPort.Handle(new GenericResponse<VerifyTokenResponse>(new VerifyTokenResponse
                    {
                        Message = "توکن معتبر نمی‌باشد. لطفاً دوباره وارد شوید.",
                        Status = 401,
                        Data = null
                    }));
                    return;
                }

                // 2. اعتبارسنجی و خواندن توکن JWT
                var tokenHandler = new JwtSecurityTokenHandler();
                var jwtSecret = "a1b32c5e-8f1d-5a3c-8d5e-2f6a5b4c9d0e";
                var key = Encoding.ASCII.GetBytes(jwtSecret);

                try
                {
                    var tokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new SymmetricSecurityKey(key),
                        ValidateIssuer = false,
                        ValidateAudience = false,
                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.Zero
                    };

                    // اعتبارسنجی توکن
                    var principal = tokenHandler.ValidateToken(token, tokenValidationParameters, out SecurityToken validatedToken);
                    var jwtToken = (JwtSecurityToken)validatedToken;

                    // 3. خواندن Claim ها از توکن
                    var userIdClaim = jwtToken.Claims.FirstOrDefault(x => x.Type == "UserID" || x.Type == "uid" || x.Type == JwtRegisteredClaimNames.Sub);
                    var usernameClaim = jwtToken.Claims.FirstOrDefault(x => x.Type == "Username" || x.Type == JwtRegisteredClaimNames.UniqueName);
                    var roleClaim = jwtToken.Claims.FirstOrDefault(x => x.Type == "Role" || x.Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/role");
                    var emailClaim = jwtToken.Claims.FirstOrDefault(x => x.Type == "Email" || x.Type == JwtRegisteredClaimNames.Email);
                    var fullnameClaim = jwtToken.Claims.FirstOrDefault(x => x.Type == "IP" || x.Type == "name");

                    if (userIdClaim == null)
                    {
                        outputPort.Handle(new GenericResponse<VerifyTokenResponse>(new VerifyTokenResponse
                        {
                            Message = "ساختار توکن نامعتبر است. لطفاً دوباره وارد شوید.",
                            Status = 401,
                            Data = null
                        }));
                        return;
                    }

                    // 4. جستجوی کاربر در دیتابیس
                    var user = await _db.UserTBLs.FirstOrDefaultAsync(u => u.UUID == userIdClaim.Value);

                    if (user == null)
                    {
                        // کاربر یافت نشد
                        outputPort.Handle(new GenericResponse<VerifyTokenResponse>(new VerifyTokenResponse
                        {
                            Message = "کاربر یافت نشد. در صورت لزوم می‌توانید <a href='https://vc2.hekmateislami.com/signup'>ثبت نام</a> کنید",
                            Status = 404,
                            Data = null
                        }));
                        return;
                    }

                    // 5. بررسی انقضای توکن در دیتابیس (اختیاری - برای قابلیت Logout از همه دستگاه‌ها)
                    var tokenHash = _commonMethods.HashToken(token);

                    var isTokenRevoked = await _db.UserRevokeTokenTBL.AnyAsync(rt => rt.TokenHash == tokenHash && rt.IsRevoked);
                    if (isTokenRevoked)
                    {
                        outputPort.Handle(new GenericResponse<VerifyTokenResponse>(new VerifyTokenResponse
                        {
                            Message = "توکن شما منقضی شده است. لطفاً دوباره وارد شوید.",
                            Status = 401,
                            Data = null
                        }));
                        return;
                    }

                    // 6. به‌روزرسانی آخرین فعالیت کاربر
                    //user.LastActivity = DateTime.UtcNow;
                    await _db.SaveChangesAsync();

                    // 7. ساخت پاسخ موفقیت‌آمیز
                    var response = new MiniUserJSON
                    {
                        ID = user.ID,
                        UID = user.UUID?.ToString() ?? userIdClaim.Value,
                        Fullname = user.GetName() ?? fullnameClaim?.Value ?? "",
                        Username = user.Username ?? usernameClaim?.Value ?? "",
                        Email = user.Email ?? emailClaim?.Value ?? "",
                        Role = user.GetRole() ?? roleClaim?.Value ?? "User",
                        IsVIPMember = user.IsMemberVIP,
                        NationalCode = user.NationalCode,
                        Phone = user.PhoneNumber,
                        IsValid = true,
                        Permissions = user.GetUserPermissions() // متد برای گرفتن دسترسی‌ها
                    };

                    outputPort.Handle(new GenericResponse<VerifyTokenResponse>(new VerifyTokenResponse
                    {

                        Message = "success",
                        Status = 200,
                        Data = response
                    }));
                }
                catch (SecurityTokenExpiredException)
                {
                    outputPort.Handle(new GenericResponse<VerifyTokenResponse>(new VerifyTokenResponse
                    {
                        Message = "توکن منقضی شده است. لطفاً دوباره وارد شوید.",
                        Status = 401,
                        Data = null
                    }));
                }
                catch (SecurityTokenInvalidSignatureException)
                {
                    outputPort.Handle(new GenericResponse<VerifyTokenResponse>(new VerifyTokenResponse
                    {
                        Message = "امضای توکن نامعتبر است. ممکن است توکن دستکاری شده باشد.",
                        Status = 401,
                        Data = null
                    }));
                }
                catch (Exception ex)
                {
                    // لاگ خطا
                    Console.WriteLine($"Token validation error: {ex.Message}");

                    outputPort.Handle(new GenericResponse<VerifyTokenResponse>(new VerifyTokenResponse
                    {
                        Message = "خطا در اعتبارسنجی توکن. لطفاً دوباره وارد شوید.",
                        Status = 500,
                        Data = null
                    }));
                }
            }
            catch (Exception ex)
            {
                outputPort.Handle(new GenericResponse<VerifyTokenResponse>(new VerifyTokenResponse
                {
                    Message = $"خطا در سرور: {ex.Message}",
                    Status = 500,
                    Data = null
                }));
            }
        }


    }
    #endregion

    #region SignInUserPanel
    public class SignInUserPanelUseCase : ISignInUserPanelUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IMediator _mediator;

        public SignInUserPanelUseCase(IDBContext repository,
            IMediator _mediator,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this._mediator = _mediator;
        }

        public async Task handleAsync(SignInUserPanelRequest message,
            IOutPutPort<GenericResponse<SignInUserPanelResponse>> outputPort)
        {
            byte[] seenHash, seenSalt;

            UserTBL user;
            _commonMethods.CreatePasswordHash(message.Password, out seenHash, out seenSalt);

            if (int.TryParse(message.Username, out int o))
            {
                outputPort.Handle(new GenericResponse<SignInUserPanelResponse>(new SignInUserPanelResponse
                {
                    Message = "نام کاربری  باید با حرف اغاز شود",
                    Status = 400,

                }));
                return;
            }
            if (message.Username.Length < 4)
            {
                outputPort.Handle(new GenericResponse<SignInUserPanelResponse>(new SignInUserPanelResponse
                {
                    Message = "نام کاربری  باید حداقل چهار حرف باشد",
                    Status = 400,

                }));
                return;
            }

            if (_db.UserTBLs.Any(e => e.Email == message.Email || e.Username == message.Username))
            {
                outputPort.Handle(new GenericResponse<SignInUserPanelResponse>(new SignInUserPanelResponse
                {
                    Message = "نام کاربری  یا ادرس ایمیل تکراری میباشد",
                    Status = 400,

                }));
                return;
            }
            if (!_db.UserTBLs.Any(e => e.Email == message.Email))
            {
                string id = IdGenerator.GenerateId(2);
                while (_db.UserTBLs.Any(e => e.UUID == id))
                    id = IdGenerator.GenerateId(2);

                user = new UserTBL
                {
                    Email = message.Email,
                    Firstname = message.Name,
                    PasswordSalt = seenSalt,
                    PasswordHash = seenHash,
                    Type = MainEntity_Types.USER_USER,
                    Status = MainEntity_Status.USER_ACTIVATED_BY_SIGN_UP_SITE,
                    IPList = new List<string>() { message.GeneralHeaders.RequestedIP },
                    AllowedGUID = new List<Guid>() { Guid.NewGuid() },
                    UUID = id,
                    Explain = message.Explain.Contains("کاربر معمولی") ? null : message.Explain,
                    Username = message.Username
                };
                _db.UserTBLs.Add(user);
                _db.SaveChanges();
                await this._mediator.Publish(new UserUpdatedEvent
                {
                    Action = "Create",
                    UserId = user.ID
                });
                string token = Statics.GenerateJWTLoginVC2(user, message.GeneralHeaders);
                outputPort.Handle(new GenericResponse<SignInUserPanelResponse>(new SignInUserPanelResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = new DTO.Models.JWTTokenJSON
                    {
                        Token = token
                    }
                }));
                var hashed = _commonMethods.HashToken(token);
                _db.UserRevokeTokenTBL.Add(new UserRevokeTokenTBL
                {
                    IDUserTBL = user.ID,
                    IsRevoked = false,
                    TokenHash = hashed,
                    Token = token,
                    Status = MainEntity_Status.Enabled,
                    Type = MainEntity_Types.Normal,
                    Explain = "signup"
                });
                _db.SaveChanges();
                return;
            }
            outputPort.Handle(new GenericResponse<SignInUserPanelResponse>(new SignInUserPanelResponse
            {
                Message = "یوزر وجود دارد",
                Status = 400,
                Data = new DTO.Models.JWTTokenJSON
                {
                    Token = null
                }
            }));


            //if (user.AddIP(message.GeneralHeaders.RequestedIP))
            //{
            //    _db.Update(user);
            //    _db.SaveChanges();
            //}



        }
    }
    #endregion

    #region NewMeeting
    public class NewMeetingUseCase : INewMeetingUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;

        public NewMeetingUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(NewMeetingRequest message,
            IOutPutPort<GenericResponse<NewMeetingResponse>> outputPort)
        {
            try
            {
                UserTBL user = new UserTBL
                {
                    UUID = message.UUID,
                    Email = message.Email,
                    Firstname = message.Firstname,
                    NationalCode = message.NationalCode,
                    PhoneNumber = message.PhoneNumber,
                    Type = UserTBL.MapRoleToType(message.Role),
                    Status = MainEntity_Status.USER_ACTIVATED_BY_CREATING_MEETING
                };
                Statics.Log("NewMeetingUseCase", message.RoomName);
                user = await _commonMethods.NewUser(user);
                if (user.AddIP(message.GeneralHeaders.RequestedIP))
                {
                    _db.Update(user);
                    _db.SaveChanges();
                }
                if (!UserTBL.TYPE_ALLOWED_MEET_CREATE.Contains(user.Type))
                {
                    outputPort.Handle(new GenericResponse<NewMeetingResponse>(new NewMeetingResponse
                    {
                        Message = "ok",
                        Status = 202,
                    }));
                    return;
                }
                if (!_db.RoomTBLs.Any(e => e.FriendlyID == message.RoomID))
                {
                    _db.RoomTBLs.Add(new RoomTBL
                    {
                        FriendlyID = message.RoomID,
                        IDOwnerTBL = user.ID,
                        Title = message.RoomName == null ? "" : message.RoomName,
                        BBB_MeetID = message.MeetID.Split("-")[0],
                        RecordRoom = true,
                        RequiredAdminAcceptToView = false,
                        RequiredLoginToView = false,

                    });
                    _db.SaveChanges();
                }
                MeetingTBL? meet = new MeetingTBL
                {
                    RoomFriendlyID = message.RoomID,
                    MeetID = message.MeetID,
                    Type = MainEntity_Types.MEET_GREEN_LIGHT,
                    Status = MainEntity_Status.MEETING_STARTED_LATER,
                    JalaliDate = Statics.ToJalaliDate(DateTime.Now),
                    DateInsert = DateTime.UtcNow,

                    IDCreator = user.ID
                };

                meet = await _commonMethods.NewMeeting(meet);

                meet = await _db.MeetingTBLs.Include(e => e.Creator)
                    .Include(e => e.Teacher).Include(e => e.RoomTBL)
                    .Include(e => e.UserTBLToMeetingTBLs).ThenInclude(e => e.UserTBL)
                    .FirstOrDefaultAsync(e => e.ID == meet.ID);
                if (meet == null) return;
                var teachers = meet.UserTBLToMeetingTBLs.Where(e => e.Type == MainEntity_Types.USER_TEACHER).Select(e => e.UserTBL).ToList();

                outputPort.Handle(new GenericResponse<NewMeetingResponse>(new NewMeetingResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = new DTO.Models.MeetJSON
                    {
                        JWT = new DTO.Models.JWTTokenJSON
                        {
                            Token = meet.JWT
                        },
                        Creator = new DTO.Models.MiniUserJSON
                        {
                            Fullname = $"{meet.Creator.Firstname} {meet.Creator.LastName}",
                            ID = meet.Creator.ID,
                        },
                        Teacher = teachers.Select(r => new DTO.Models.MiniUserJSON
                        {
                            Fullname = $"{r.Firstname} {r.LastName}",
                            ID = r.ID,
                        }).ToList(),
                        Room = new DTO.Models.MiniRoomJSON
                        {
                            RoomID = meet.RoomFriendlyID,
                            IsSubscribed = meet.RoomTBL.IsSubscribed,
                            Title = meet.RoomTBL.Title
                        },
                        JalaliDate = meet.JalaliDate,
                        MeetID = meet.MeetID,
                        StartedTime = meet.DateInsert.TimeOfDay.ToString(),
                        Status = MeetingTBL.GetStatusString(meet.Status),
                        Title = meet.Title
                    }
                }));
            }
            catch (Exception e)
            {
                Statics.Log($"NewMeetingUseCase exception", e.InnerException.Message);
                outputPort.Handle(new GenericResponse<NewMeetingResponse>(new NewMeetingResponse
                {
                    Message = e.Message,
                    Status = 400,
                }));
                return;
            }


        }
    }
    #endregion

    #region UpdateMeeting
    public class UpdateMeetingUseCase : IUpdateMeetingUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;

        public UpdateMeetingUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(UpdateMeetingRequest message,
            IOutPutPort<GenericResponse<UpdateMeetingResponse>> outputPort)
        {
            var init = await _commonMethods.Initialize<UpdateMeetingRequest>(message);
            var user = init.Item1;
            var meet = init.Item2;

            if (!await _commonMethods.CheckUserAccessibilityToMeet(user, meet, "UpdateMeeting"))
            {
                outputPort.Handle(new GenericResponse<UpdateMeetingResponse>(new UpdateMeetingResponse
                {
                    Message = "forbidden",
                    Status = 403,
                }));
                return;
            }
            if (string.IsNullOrEmpty(message.Title))
            {
                List<UserTBL> teachers = _db.UserTBLToMeetingTBLs.Where(e => e.MeetingTBL.IDTeacher != null && e.Type == MainEntity_Types.USER_TEACHER && e.MeetID == meet.MeetID).Select(e => e.UserTBL).ToList();

                outputPort.Handle(new GenericResponse<UpdateMeetingResponse>(new UpdateMeetingResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = new DTO.Models.MeetJSON
                    {
                        JWT = new DTO.Models.JWTTokenJSON
                        {
                            Token = meet.JWT
                        },
                        Creator = new DTO.Models.MiniUserJSON
                        {
                            Fullname = $"{meet.Creator.Firstname} {meet.Creator.LastName}",
                            ID = meet.Creator.ID,
                        },
                        Teacher = teachers.Select(r => new DTO.Models.MiniUserJSON
                        {
                            Fullname = $"{r.Firstname} {r.LastName}",
                            ID = r.ID,
                        }).ToList(),
                        Room = new DTO.Models.MiniRoomJSON
                        {
                            RoomID = meet.RoomFriendlyID,
                            IsSubscribed = meet.RoomTBL.IsSubscribed,
                            Title = meet.RoomTBL.Title
                        },
                        JalaliDate = meet.JalaliDate,
                        MeetID = meet.MeetID,
                        StartedTime = meet.DateInsert.TimeOfDay.ToString(),
                        Status = MeetingTBL.GetStatusString(meet.Status),
                        Title = meet.Title
                    }
                }));
                return;
            }
            else
            {

                meet.Title = message.Title;
                meet.JalaliDate = message.JalaliDate;
                meet.Status = MainEntity_Status.MEETING_LIVE;
                List<UserTBL> teachers = new List<UserTBL>();

                Statics.Log("UpdateMeeting", JsonConvert.SerializeObject(message.Teacher));

                foreach (var t in message.Teacher)
                {

                    UserTBL teacher = null;
                    if (_db.UserTBLs.Any(
                        e => (e.Firstname + " " + e.LastName).Trim() == t
                            && e.Status == MainEntity_Status.USER_ACTIVE
                            && e.Type == MainEntity_Types.USER_TEACHER
                    ))
                    {
                        Statics.Log("UpdateMeeting", $"{t} existed user!");

                        teacher = _db.UserTBLs.FirstOrDefault(
                            e => (e.Firstname + " " + e.LastName).Trim() == t
                            && e.Status == MainEntity_Status.USER_ACTIVE
                            && e.Type == MainEntity_Types.USER_TEACHER
                        );
                        teachers.Add(teacher);
                    }
                    else
                    {
                        teacher = new UserTBL
                        {
                            Firstname = t,
                            Type = MainEntity_Types.USER_TEACHER,
                            Status = MainEntity_Status.USER_ACTIVE,
                            Username = t,
                            UUID = new Random().NextInt64(-999999999999999999, -99999999999999999).ToString()
                        };
                        teachers.Add(teacher);
                        _db.UserTBLs.Add(teacher);
                        _db.SaveChanges();
                    }
                    if (!_db.UserTBLToMeetingTBLs.Any(e => e.UUID == teacher.UUID && e.MeetID == meet.MeetID))
                    {
                        _db.UserTBLToMeetingTBLs.Add(new UserTBLToMeetingTBL
                        {
                            MeetID = meet.MeetID,
                            Type = MainEntity_Types.USER_TEACHER,
                            Status = MainEntity_Status.MEETING_STARTED_LATER,
                            UUID = teacher.UUID,
                            UserMeetID = "TEACHER",
                            Role = "Teacher",
                            UserNickName = "Teacher",
                            IsCertificated = false,
                            TokenJWT = "nope",
                            TimeSpendSeconds = 0,

                        });
                        _db.SaveChanges();
                    }

                }


                meet.IDTeacher = teachers[teachers.Count - 1].ID;
                meet.Teacher = teachers[teachers.Count - 1];
                _db.Update(meet);
                _db.SaveChanges();

                outputPort.Handle(new GenericResponse<UpdateMeetingResponse>(new UpdateMeetingResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = new DTO.Models.MeetJSON
                    {
                        JWT = new DTO.Models.JWTTokenJSON
                        {
                            Token = meet.JWT
                        },
                        Creator = new DTO.Models.MiniUserJSON
                        {
                            Fullname = $"{meet.Creator.Firstname} {meet.Creator.LastName}",
                            ID = meet.Creator.ID,
                        },
                        Teacher = teachers.Select(r => new DTO.Models.MiniUserJSON
                        {
                            Fullname = $"{r.Firstname} {r.LastName}",
                            ID = r.ID,
                        }).ToList(),
                        Room = new DTO.Models.MiniRoomJSON
                        {
                            RoomID = meet.RoomFriendlyID,
                            IsSubscribed = meet.RoomTBL.IsSubscribed,
                            Title = meet.RoomTBL.Title
                        },
                        JalaliDate = meet.JalaliDate,
                        MeetID = meet.MeetID,
                        StartedTime = meet.DateInsert.TimeOfDay.ToString(),
                        Status = MeetingTBL.GetStatusString(meet.Status),
                        Title = meet.Title
                    }
                }));
            }

        }
    }
    #endregion

    #region SencCheckListOfAttends
    public class SencCheckListOfAttendsUseCase : ISencCheckListOfAttendsUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;

        public SencCheckListOfAttendsUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(SencCheckListOfAttendsRequest message,
            IOutPutPort<GenericResponse<SencCheckListOfAttendsResponse>> outputPort)
        {
            var init = await _commonMethods.Initialize<SencCheckListOfAttendsRequest>(message);
            var user = init.Item1;
            var meet = init.Item2;

            if (!await _commonMethods.CheckUserAccessibilityToMeet(user, meet, "SencCheckListOfAttends"))
            {
                outputPort.Handle(new GenericResponse<SencCheckListOfAttendsResponse>(new SencCheckListOfAttendsResponse
                {
                    Message = "forbidden",
                    Status = 403,
                }));
                return;
            }
            var r = _db.UserTBLToMeetingTBLs.Where(e => e.MeetID == meet.MeetID).Include(e => e.UserTBL).ToList();
            if (message.Attends != null && message.Attends.Count > 0)
            {
                foreach (var a in message.Attends)
                {
                    if (r.Any(e => a.ID == e.UserTBL.ID))
                    {
                        var userTBL = r.FirstOrDefault(e => a.ID == e.UserTBL.ID);
                        userTBL.IsMember = a.IsMember;
                        userTBL.Explain = $"last={DateTime.UtcNow}";
                        _db.Update(userTBL);
                    }
                }
                _db.SaveChanges();
            }
            outputPort.Handle(new GenericResponse<SencCheckListOfAttendsResponse>(new SencCheckListOfAttendsResponse
            {
                Message = "ok",
                Status = 0200,
            }));
            return;
        }
    }
    #endregion

    #region GetAttendsInBBBForAdmin
    public class GetAttendsInBBBForAdminUseCase : IGetAttendsInBBBForAdminUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;

        public GetAttendsInBBBForAdminUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(GetAttendsInBBBForAdminRequest message,
            IOutPutPort<GenericResponse<GetAttendsInBBBForAdminResponse>> outputPort)
        {
            var init = await _commonMethods.Initialize<GetAttendsInBBBForAdminRequest>(message);
            var user = init.Item1;
            var meet = init.Item2;

            if (!await _commonMethods.CheckUserAccessibilityToMeet(user, meet, "GetAttendsInBBBForAdmin"))
            {
                outputPort.Handle(new GenericResponse<GetAttendsInBBBForAdminResponse>(new GetAttendsInBBBForAdminResponse
                {
                    Message = "forbidden",
                    Status = 403,
                }));
                return;
            }
            var r = _db.UserTBLToMeetingTBLs.Where(e => e.MeetID == meet.MeetID).Include(e => e.UserTBL)
                .Select(e => new
                {
                    e.Role,
                    userID = e.UserTBL.ID,
                    e.ID,
                    name = e.UserTBL.GetName(),
                    UserNickName = e.UserNickName,
                    e.UserTBL.IsMemberVIP,
                    hasAccount = e.UserTBL.Type == MainEntity_Types.USER_USER
                }).ToList();


            outputPort.Handle(new GenericResponse<GetAttendsInBBBForAdminResponse>(new GetAttendsInBBBForAdminResponse
            {
                Message = "forbidden",
                Status = 403,
                Data = r
            }));

        }
    }
    #endregion

    #region NewUserMettings
    public class NewUserMettingsUseCase : INewUserMettingsUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings bbb { get; }
        public NewUserMettingsUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bbb
            )
        {
            _db = repository;
            this.bbb = bbb;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(NewUserMettingsRequest message,
            IOutPutPort<GenericResponse<NewUserMettingsResponse>> outputPort)
        {
            try
            {
                if (message.GeneralHeaders.JWTMeetingUserToken == null)
                    return;
                UserTBL user = new UserTBL
                {
                    UUID = message.UUID,
                    Email = message.Email,
                    Firstname = message.Firstname,
                    NationalCode = message.NationalCode,
                    PhoneNumber = message.PhoneNumber,
                    Status = MainEntity_Status.USER_ACTIVATED_BY_JOINING_MEETING,
                    Type = UserTBL.MapRoleToType(message.Role),
                };

                user = await _commonMethods.NewUser(user);
                if (user.AddIP(message.GeneralHeaders.RequestedIP))
                {
                    _db.Update(user);
                    _db.SaveChanges();
                }
                if (!user.AllowedGUID.Any())
                {
                    Guid g = Guid.NewGuid();
                    while (_db.UserTBLs.Any(e => e.AllowedGUID.Any(r => r == g)))
                    {
                        g = Guid.NewGuid();
                    }
                    user.AddGuid(g);

                }
                _db.Update(user);
                _db.SaveChanges();

                var meet = await _commonMethods.GetMeetWithoutID(message.MeetID);
                if (meet == null)
                {
                    outputPort.Handle(new GenericResponse<NewUserMettingsResponse>(new NewUserMettingsResponse
                    {
                        Message = "no meet yet",
                        Status = 404
                    }));
                    return;
                }

                var userMeet = await _db.UserTBLToMeetingTBLs.FirstOrDefaultAsync(e => e.MeetID == meet.MeetID && e.UUID == message.UUID);
                string jwtUser = Statics.GenerateJWTUser(user, userMeet);

                var attend = await bbb.GetAttendeeByUserId(meet.RoomFriendlyID, message.ExtId);


                if (string.IsNullOrEmpty(user.Firstname))
                {
                    user.Firstname = message.NickName;
                    _db.UserTBLs.Update(user);
                    _db.SaveChanges();
                }

                userMeet = await _commonMethods.NewUserMeeting(new UserTBLToMeetingTBL
                {
                    MeetID = meet.MeetID,
                    UUID = message.UUID,
                    TokenJWT = jwtUser,
                    Explain = message.Role,
                    Type = UserTBL.MapRoleToType(message.Role),
                    Status = MainEntity_Status.MEETING_STARTED_LATER,
                    Role = message.Role,
                    IsMember = user.IsMemberVIP,
                    UserMeetID = message.MeetUserID,
                    Phone = string.IsNullOrEmpty(attend.Phone) ? "" : attend.Phone,
                    NationalCode = string.IsNullOrEmpty(attend.NationalCode) ? "" : attend.NationalCode,
                    IPList = new List<string>() { message.GeneralHeaders.RequestedIP },
                    UserNickName = message.NickName,
                    TimeSpendSeconds = 0,
                    IsCertificated = false,
                });



                if (!_db.UserTBLToMeetingTBLMuiltiJoinTBLs.Any(e => e.IDUserTBLToMeetingTBL == userMeet.ID && e.UserMeetID == message.MeetUserID))
                {
                    _db.UserTBLToMeetingTBLMuiltiJoinTBLs.Add(new UserTBLToMeetingTBLMuiltiJoinTBL
                    {
                        IDUserTBLToMeetingTBL = userMeet.ID,
                        UserMeetID = message.MeetUserID,
                        IPList = message.GeneralHeaders.RequestedIP + "",
                    });
                    _db.SaveChanges();

                }
                if (userMeet.Phone != attend.Phone || userMeet.NationalCode != attend.NationalCode)
                {
                    userMeet.Phone = string.IsNullOrEmpty(attend.Phone) ? "-null-" : attend.Phone;
                    userMeet.NationalCode = string.IsNullOrEmpty(attend.NationalCode) ? "-null-" : attend.NationalCode;

                    _db.Update(userMeet);
                    _db.SaveChanges();
                }
                if (!userMeet.IPList.Contains(message.GeneralHeaders.RequestedIP))
                {
                    userMeet.IPList.Add(message.GeneralHeaders.RequestedIP);
                    _db.Update(userMeet);
                    _db.SaveChanges();
                }

                meet = await _db.MeetingTBLs.Include(e => e.Creator)
                    .Include(e => e.Teacher).Include(e => e.RoomTBL)
                    .Include(e => e.UserTBLToMeetingTBLs).ThenInclude(e => e.UserTBL)
                    .FirstOrDefaultAsync(e => e.ID == meet.ID);
                if (meet == null) return;
                var teachers = meet.UserTBLToMeetingTBLs.Where(e => e.Type == MainEntity_Types.USER_TEACHER).Select(e => e.UserTBL).ToList();

                outputPort.Handle(new GenericResponse<NewUserMettingsResponse>(new NewUserMettingsResponse
                {
                    Message = "ok",
                    Status = 200,
                    User = userMeet.TokenJWT,
                    Data = new DTO.Models.MeetJSON
                    {
                        JWT = new DTO.Models.JWTTokenJSON
                        {
                            Token = meet.JWT
                        },
                        Creator = new DTO.Models.MiniUserJSON
                        {
                            Fullname = $"{meet.Creator.Firstname} {meet.Creator.LastName}",
                            ID = meet.Creator.ID,
                        },
                        Teacher = teachers.Select(r => new DTO.Models.MiniUserJSON
                        {
                            Fullname = $"{r.Firstname} {r.LastName}",
                            ID = r.ID,
                        }).ToList(),
                        Room = new DTO.Models.MiniRoomJSON
                        {
                            RoomID = meet.RoomFriendlyID,
                            IsSubscribed = meet.RoomTBL.IsSubscribed,
                            Title = meet.RoomTBL.Title
                        },
                        JalaliDate = meet.JalaliDate,
                        MeetID = meet.MeetID,
                        StartedTime = meet.DateInsert.TimeOfDay.ToString(),
                        Status = MeetingTBL.GetStatusString(meet.Status),
                        Title = meet.Title
                    }
                }));

            }
            catch (Exception e)
            {
                Statics.Log("NewUserMettings" + "exception " + e.Message + e.InnerException, e);
                outputPort.Handle(new GenericResponse<NewUserMettingsResponse>(new NewUserMettingsResponse
                {
                    Message = e.Message + e.InnerException,
                    Status = 400,
                }));
            }
        }
    }
    #endregion              //

    #region NewUserMeetingLog
    public class NewUserMeetingLogUseCase : INewUserMeetingLogUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;

        public NewUserMeetingLogUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(NewUserMeetingLogRequest message,
            IOutPutPort<GenericResponse<NewUserMeetingLogResponse>> outputPort)
        {
            try
            {

                outputPort.Handle(new GenericResponse<NewUserMeetingLogResponse>(new NewUserMeetingLogResponse
                {
                    Message = "ok",
                    Status = 200,

                }));
                Statics.Log("NewUserMeetingLogRequest", JsonConvert.SerializeObject(message));

                var init = await _commonMethods.Initialize<NewUserMeetingLogRequest>(message);
                var user = init.Item1;
                var meet = init.Item2;
                var userMeet = _db.UserTBLToMeetingTBLs
                    .Include(e => e.UserTBLToMeetingTBLLogs)
                    .FirstOrDefault(e => e.MeetID == meet.MeetID && e.UUID == user.UUID);
                Statics.Log("NewUserMeetingLogRequest", userMeet.ID.ToString());
                UserTBLToMeetingTBLLogs? log = new UserTBLToMeetingTBLLogs
                {
                    Type = UserTBL.MapRoleToType(message.Role),
                    Status = MainEntity_Status.LOG_NORMAL,
                    Key = message.KeyLog,
                    Value = message.ValueLog,
                    Explain = message.Role,
                    DateInsert = DateTime.UtcNow,
                    UserMeetID = message.MeetUserID,
                    IDUserTBLToMeetingTBL = userMeet.ID,
                    OS = message.OS + "/$$" + message.GeneralHeaders.Agent + "/$$" + message.GeneralHeaders.RequestedDevice + "/$$" + message.GeneralHeaders.Referer
                };
                if (userMeet.UserTBLToMeetingTBLLogs.Any(e => e.UserMeetID == message.MeetUserID))
                {
                    Statics.Log("NewUserMeetingLogRequest", $"Has meeting logs with that {message.KeyLog}");
                    var logs = userMeet.UserTBLToMeetingTBLLogs.OrderByDescending(e => e.ID);
                    if (message.KeyLog.ToLower() == "join")
                    {
                        Statics.Log("NewUserMeetingLogRequest", $"message is join {message.KeyLog}");
                        if (logs.Any(e => e.Key == "join" && e.Status == MainEntity_Status.LOG_NORMAL))
                        {
                            Statics.Log("NewUserMeetingLogRequest", $"return shod chon {message.KeyLog}");
                            return;
                        }
                    }
                    if (message.KeyLog.ToLower() == "left")
                    {
                        Statics.Log("NewUserMeetingLogRequest", $"Left omad to {message.KeyLog}");
                        _db.UserTBLToMeetingTBLLogs
                            .Where(e => e.IDUserTBLToMeetingTBL == userMeet.ID && e.Key == "JOIN")
                            .ExecuteUpdate(e => e.SetProperty(r => r.Status, MainEntity_Status.LOG_KILLED));
                        _db.UserTBLToMeetingTBLLogs
                           .Where(e => e.IDUserTBLToMeetingTBL == userMeet.ID && e.Key == "LEFT")
                           .ExecuteUpdate(e => e.SetProperty(r => r.Status, MainEntity_Status.LOG_KILLED));
                        Statics.Log("NewUserMeetingLogRequest", $"Left Tamomshod {message.KeyLog}");
                    }
                }


                _db.UserTBLToMeetingTBLLogs.Add(log);
                _db.SaveChanges();
                Statics.Log("NewUserMeetingLogRequest", $"Add shod--> {message.KeyLog}");

                outputPort.Handle(new GenericResponse<NewUserMeetingLogResponse>(new NewUserMeetingLogResponse
                {
                    Message = "inserted",
                    Status = 200,

                }));

            }
            catch (Exception e)
            {
                Statics.Log("NewUserMeetingLogRequest FAILED", e.Message);

            }
        }
    }
    #endregion

    #region NewUserMeetingLogFromModerator
    public class NewUserMeetingLogFromModeratorUseCase : INewUserMeetingLogFromModeratorUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;

        public NewUserMeetingLogFromModeratorUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(NewUserMeetingLogFromModeratorRequest message,
            IOutPutPort<GenericResponse<NewUserMeetingLogFromModeratorResponse>> outputPort)
        {
            try
            {

                var init = await _commonMethods.Initialize<NewUserMeetingLogFromModeratorRequest>(message);
                var user = init.Item1;
                var meet = init.Item2;
                Statics.Log("NewUserMeetingLogFromModeratorUseCase", JsonConvert.SerializeObject(message));

                if (!UserTBL.TYPE_ALLOWED_LOG_FOR_OTHERS.Contains(user.Type))
                {
                    outputPort.Handle(new GenericResponse<NewUserMeetingLogFromModeratorResponse>(new NewUserMeetingLogFromModeratorResponse
                    {
                        Message = "ok",
                        Status = 403,
                    }));
                    return;
                }
                if (_db.UserTBLToMeetingTBLs.Any(e => e.MeetID == meet.MeetID))
                {
                    Statics.Log("NewUserMeetingLogFromModeratorUseCase", $"any meet.MeetID {meet.MeetID}");


                    var userMeet = _db.UserTBLToMeetingTBLs
                        .Include(e => e.UserTBLToMeetingTBLLogs)
                        .FirstOrDefault(e => e.MeetID == meet.MeetID);

                    Statics.Log("NewUserMeetingLogFromModeratorUseCase", $"any userMeet {userMeet.ID}");
                    Statics.Log("NewUserMeetingLogFromModeratorUseCase", $"log creatingggg {JsonConvert.SerializeObject(message.GeneralHeaders)}");

                    UserTBLToMeetingTBLLogs? log = new UserTBLToMeetingTBLLogs
                    {
                        Type = UserTBL.MapRoleToType(message.Role),
                        Status = MainEntity_Status.MEETING_STARTED_LATER,
                        Key = message.KeyLog,
                        Value = message.ValueLog,
                        DateInsert = DateTime.UtcNow,
                        Explain = message.Role,
                        UserMeetID = message.MeetUserID,
                        IDUserTBLToMeetingTBL = userMeet.ID,
                        OS = message.ExtId + "/$$" + message.GeneralHeaders.Agent + "/$$" + message.GeneralHeaders.RequestedDevice + "/$$" + message.GeneralHeaders.Referer,

                    };
                    Statics.Log("NewUserMeetingLogFromModeratorUseCase", $"log created");

                    if (userMeet.UserTBLToMeetingTBLLogs.Any(e => e.UserMeetID == message.MeetUserID))
                    {
                        Statics.Log("NewUserMeetingLogFromModeractorUseCase", $"Has meeting logs with that {message.KeyLog}");
                        var logs = userMeet.UserTBLToMeetingTBLLogs.OrderByDescending(e => e.ID);
                        if (message.KeyLog.ToLower() == "join")
                        {
                            Statics.Log("NewUserMeetingLogFromModeratorUseCase", $"message is join {message.KeyLog}");
                            if (logs.Any(e => e.Key == "join" && e.Status == MainEntity_Status.LOG_NORMAL))
                            {
                                Statics.Log("NewUserMeetingLogFromModeratorUseCase", $"return shod chon {message.KeyLog}");
                                return;
                            }
                        }
                        if (message.KeyLog.ToLower() == "left")
                        {
                            Statics.Log("NewUserMeetingLogFromModeratorUseCase", $"Left omad to {message.KeyLog}");
                            _db.UserTBLToMeetingTBLLogs
                                .Where(e => e.IDUserTBLToMeetingTBL == userMeet.ID && e.Key == "JOIN")
                                .ExecuteUpdate(e => e.SetProperty(r => r.Status, MainEntity_Status.LOG_KILLED));
                            _db.UserTBLToMeetingTBLLogs
                               .Where(e => e.IDUserTBLToMeetingTBL == userMeet.ID && e.Key == "LEFT")
                               .ExecuteUpdate(e => e.SetProperty(r => r.Status, MainEntity_Status.LOG_KILLED));
                            Statics.Log("NewUserMeetingLogFromModeratorUseCase", $"Left Tamomshod {message.KeyLog}");
                        }
                    }
                    _db.UserTBLToMeetingTBLLogs.Add(log);
                    Statics.Log("NewUserMeetingLogFromModeratorUseCase", $"SavingDB");

                    _db.SaveChanges();
                }

            }
            catch (Exception e)
            {
                Statics.Log("NewUserMeetingLogFromModeratorUseCase FAILED", $"{e.Message} {e.StackTrace} {e.Source} {e.HelpLink} ");
                outputPort.Handle(new GenericResponse<NewUserMeetingLogFromModeratorResponse>(new NewUserMeetingLogFromModeratorResponse
                {
                    Message = "ERRROR",
                    Status = 403,

                }));
                return;
            }
            outputPort.Handle(new GenericResponse<NewUserMeetingLogFromModeratorResponse>(new NewUserMeetingLogFromModeratorResponse
            {
                Message = "ok",
                Status = 200,

            }));

        }
    }
    #endregion

    #region GetTeacherList
    public class GetTeacherListUseCase : IGetTeacherListUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;

        public GetTeacherListUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(GetTeacherListRequest message,
            IOutPutPort<GenericResponse<GetTeacherListResponse>> outputPort)
        {
            //Statics.Log("GetTeacherListUseCase", JsonConvert.SerializeObject(message.GeneralHeaders));

            //var init = await _commonMethods.Initialize<GetTeacherListRequest>(message);
            //var user = init.Item1;
            //var meet = init.Item2;
            //if (!UserTBL.TYPE_ALLOWED_MEET_CREATE.Contains(user.Type))
            //{
            //    outputPort.Handle(new GenericResponse<GetTeacherListResponse>(new GetTeacherListResponse
            //    {
            //        Message = "You can't access it",
            //        Status = 200,
            //        Data = meet.Teacher == null ? [] : [new MiniUserJSON{
            //            Fullname=meet.Teacher.Firstname + " " + meet.Teacher.LastName,
            //        }]
            //    }));
            //    return;
            //}

            var query = _db.UserTBLs.AsNoTracking()
                .Where(e => e.Type == MainEntity_Types.USER_TEACHER ||
                            (message.IncludeDabir && e.Type == MainEntity_Types.USER_DABIR));

            if (!string.IsNullOrWhiteSpace(message.Query))
            {
                var q = message.Query.Trim();
                query = query.Where(e =>
                    ((e.Firstname ?? "") + " " + (e.LastName ?? "")).Contains(q) ||
                    (e.Username != null && e.Username.Contains(q)));
            }

            var teachers = query
                .Select(e => new DTO.Models.MiniUserJSON
                {
                    Fullname = ((e.Firstname ?? "") + " " + (e.LastName ?? "")).Trim(),
                    ID = e.ID,
                    UID = "",
                    Role = e.Type == MainEntity_Types.USER_DABIR ? "دبیر" : "استاد"
                })
                .OrderBy(e => e.Fullname)
                .ToList();

            outputPort.Handle(new GenericResponse<GetTeacherListResponse>(new GetTeacherListResponse
            {
                Message = "ok",
                Status = 200,
                Data = teachers
            }));

        }
    }
    #endregion

    #region NewRoom
    public class NewRoomUseCase : INewRoomUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;

        public NewRoomUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(NewRoomRequest message,
            IOutPutPort<GenericResponse<NewRoomResponse>> outputPort)
        {
            UserTBL user = new UserTBL
            {
                UUID = message.UUID,
                Email = message.Email,
                Firstname = message.Firstname,
                NationalCode = message.NationalCode,
                PhoneNumber = message.PhoneNumber,
            };
            user = await _commonMethods.GetUserWithoutID(user);
            if (!UserTBL.TYPE_ALLOWED_ROOM_CREATE.Contains(user.Type))
            {
                return;
            }
            if (_db.RoomTBLs.Any(e => e.FriendlyID == message.FriendlyID))
            {
                return;
            }
            _db.RoomTBLs.Add(new RoomTBL
            {
                FriendlyID = message.FriendlyID,

                Title = message.Room,
                IDOwnerTBL = user.ID
            });
            _db.SaveChanges();
            outputPort.Handle(new GenericResponse<NewRoomResponse>(new NewRoomResponse
            {
                Message = "ok",
                Status = 200,
            }));

        }
    }
    #endregion

    #region EditRoom
    public class EditRoomRequest : BaseParentRequest, IUseCaseRequest<GenericResponse<EditRoomResponse>>
    {
        public string FriendlyID { get; set; }
        public string RoomTitle { get; set; }
        public IFormFile LogoFile { get; set; }
        public string? NajmIDBoss { get; set; }
        // Optional additional properties
        // public string Description { get; set; }
        // public string Category { get; set; }
    }

    public class EditRoomResponse : BaseParentResponce
    {
        public string FriendlyID { get; set; }
        public string RoomTitle { get; set; }
        public string Logo { get; set; }
        public string? NajmIDBoss { get; set; }
    }
    public interface IEditRoomUseCase : IUseCaseRequestHandler<EditRoomRequest, GenericResponse<EditRoomResponse>> { }

    public class EditRoomUseCase : IEditRoomUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IConfiguration _configuration;

        public EditRoomUseCase(IDBContext repository,
            IConfiguration configuration,
            IWebHostEnvironment hostingEnvironment)
        {
            _db = repository;
            _configuration = configuration;
            hosting = hostingEnvironment;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(EditRoomRequest message,
            IOutPutPort<GenericResponse<EditRoomResponse>> outputPort)
        {
            try
            {
                var user = message.GeneralHeaders?.UserTBL;

                if (user == null)
                {
                    outputPort.Handle(new GenericResponse<EditRoomResponse>(new EditRoomResponse
                    {
                        Message = "User does not have permission to edit rooms",
                        Status = 403,
                    })); return;
                }
                // Check if user has permission
                if (!user.VerifyUserPermissions("create_rooms_for_others"))
                {
                    outputPort.Handle(new GenericResponse<EditRoomResponse>(new EditRoomResponse
                    {
                        Message = "User does not have permission to edit rooms",
                        Status = 403,
                    }));
                    return;
                }

                // Find the room to edit
                var existingRoom = _db.RoomTBLs.FirstOrDefault(e => e.FriendlyID == message.FriendlyID);
                if (existingRoom == null)
                {
                    outputPort.Handle(new GenericResponse<EditRoomResponse>(new EditRoomResponse
                    {
                        Message = "Room not found",
                        Status = 404,
                    }));
                    return;
                }

                // Check if user owns this room
                if (existingRoom.IDOwnerTBL != user.ID && !user.VerifyUserPermissions("manage_admins"))
                {
                    outputPort.Handle(new GenericResponse<EditRoomResponse>(new EditRoomResponse
                    {
                        Message = "You don't have permission to edit this room",
                        Status = 403,
                    }));
                    return;
                }

                // Update room properties
                existingRoom.Title = message.RoomTitle;

                // Handle logo upload if provided
                if (message.LogoFile != null && message.LogoFile.Length > 0)
                {
                    // Delete old logo if exists
                    if (!string.IsNullOrEmpty(existingRoom.Logo))
                    {
                        var oldLogoPath = Path.Combine("C:\\hekmatFiles\\img\\rooms\\logo", existingRoom.Logo);
                        if (File.Exists(oldLogoPath))
                        {
                            File.Delete(oldLogoPath);
                        }
                    }

                    // Save new logo
                    var uploadsFolder = Path.Combine("C:\\hekmatFiles\\img\\rooms\\logo");
                    if (!Directory.Exists(uploadsFolder))
                    {
                        Directory.CreateDirectory(uploadsFolder);
                    }

                    var uniqueFileName = Guid.NewGuid().ToString() + "_." + message.LogoFile.FileName.Split(".")[1];
                    var filePath = Path.Combine(uploadsFolder, uniqueFileName);

                    using (var fileStream = new FileStream(filePath, FileMode.Create))
                    {
                        await message.LogoFile.CopyToAsync(fileStream);
                    }

                    existingRoom.Logo = Statics.CombinePath(Statics.URLFiles, "/img/rooms/logo", uniqueFileName);
                }

                // Update other properties if needed
                existingRoom.UpdatedAt = DateTime.UtcNow;
                if (!string.IsNullOrEmpty(message.NajmIDBoss))
                {
                    existingRoom.NajmIDBoss = message.NajmIDBoss;
                    existingRoom.NajmID = message.NajmIDBoss;
                }
                // existingRoom.Description = message.Description; // if you have this field
                // existingRoom.Category = message.Category; // if you have this field

                _db.RoomTBLs.Update(existingRoom);
                _db.SaveChanges();

                // Prepare response
                var response = new EditRoomResponse
                {
                    Message = "Room updated successfully",
                    Status = 200,
                    FriendlyID = existingRoom.FriendlyID,
                    RoomTitle = existingRoom.Title,
                    Logo = existingRoom.Logo,
                    NajmIDBoss = existingRoom.NajmIDBoss
                };

                outputPort.Handle(new GenericResponse<EditRoomResponse>(response));
            }
            catch (Exception ex)
            {
                outputPort.Handle(new GenericResponse<EditRoomResponse>(new EditRoomResponse
                {
                    Message = $"Error updating room: {ex.Message}",
                    Status = 500,
                }));
            }
        }
    }
    #endregion

    #region GetRooms
    public class GetRoomsUseCase : IGetRoomsUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IMemoryCache _cache;

        public GetRoomsUseCase(IDBContext repository,
            IConfiguration configuration,
            IMemoryCache memoryCache)  // ← inject IMemoryCache
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            _cache = memoryCache;
        }

        public async Task handleAsync(GetRoomsRequest message,
     IOutPutPort<GenericResponse<GetRoomsResponse>> outputPort)
        {
            try
            {
                List<DTO.Models.MiniRoomJSON>? result = null;
                long idUser = 0;
                string? userUuid = null;
                if (message.GeneralHeaders?.UserTBL?.ID != null)
                {
                    idUser = message.GeneralHeaders.UserTBL.ID;
                    userUuid = message.GeneralHeaders.UserTBL.UUID;
                }
                if (idUser == 0 && !string.IsNullOrEmpty(message.UserName))
                {
                    var u = await _db.UserTBLs.FirstOrDefaultAsync(x => x.Username == message.UserName);
                    if (u != null)
                    {
                        idUser = u.ID;
                        userUuid = u.UUID;
                    }
                }
                if (idUser == 0 && !string.IsNullOrEmpty(message.GeneralHeaders?.BBBUserToken))
                {
                    var u = await _db.UserTBLs.FirstOrDefaultAsync(x => x.UUID == message.GeneralHeaders.BBBUserToken);
                    if (u != null)
                    {
                        idUser = u.ID;
                        userUuid = u.UUID;
                    }
                }
                if (idUser == 0)
                {
                    outputPort.Handle(new GenericResponse<GetRoomsResponse>(new GetRoomsResponse
                    {
                        Message = "نام کاربری مورد نیاز است",
                        Status = 400,
                        Data = null
                    }));
                    return;
                }
                string cacheKey = $"GetRooms_User_{idUser}_Query_{message.Query ?? ""}";

                if (message.UseCache)
                {

                    // Build a unique cache key per user and query
                    if (message.GeneralHeaders.UserTBL == null)
                    {

                        return;
                    }


                    // Try to get data from cache (with error protection)
                    try
                    {
                        if (_cache.TryGetValue(cacheKey, out List<DTO.Models.MiniRoomJSON>? cachedResult))
                        {
                            result = cachedResult;
                        }
                    }
                    catch (Exception cacheEx)
                    {
                        // If cache read fails, log and continue as if cache miss
                        Statics.Log("GetRooms_CacheRead", cacheEx);
                    }
                }
                if (!await _db.RoomTBLs.AnyAsync(e => (
                            string.IsNullOrEmpty(message.Query) ||
                                e.Title.Contains(message.Query)) && (e.IDOwnerTBL == idUser || e.RoomTBLToUserTBLs.Any(r => r.ParticipatorTBL.ID == idUser || (userUuid != null && r.UUIDParticipatorTBL == userUuid)))
                            ))
                {

                    outputPort.Handle(new GenericResponse<GetRoomsResponse>(new GetRoomsResponse
                    {
                        Message = "این کاربر گروهی ندارد",
                        Status = 404,
                        Data = []
                    }));
                    return;
                }
                if (result == null)
                {
                    // Cache miss – compute data as before
                    var rooms = await _db.RoomTBLs
                        .Where(e => e.Status != MainEntity_Status.Delete && (
                            string.IsNullOrEmpty(message.Query) ||
                                e.Title.Contains(message.Query)) && (e.IDOwnerTBL == idUser || e.RoomTBLToUserTBLs.Any(r => r.ParticipatorTBL.ID == idUser || (userUuid != null && r.UUIDParticipatorTBL == userUuid)))
                        )
                                //.Include(e => e.MeetingTBLs)
                                //    .ThenInclude(m => m.UserTBLToMeetingTBLs)
                                //        .ThenInclude(um => um.UserTBL)
                                .Include(e => e.OwnerTBL).Include(e => e.RoomTBLToUserTBLs)
                        .OrderByDescending(e => e.DateInsert)
                        .Select(e => new
                        {
                            e.FriendlyID,
                            e.IsSubscribed,
                            e.Title,
                            e.DateInsert,
                            e.Type,
                            e.Status,
                            plan = e.RoomTBLPlanTBLs.Where(p => ((int)p.Status == 100 || (int)p.Status == 250) && (int)p.Type != -400 && p.Type != MainEntity_Types.PLAN_DELETED).OrderBy(e => e.StartDate).ToList(),
                            e.OwnerTBL,
                            isAdmin = _commonMethods.VerifyAdminAccessOfRoom(e, message.GeneralHeaders.UserTBL),

                            e.Avatar,
                            WaitingMembersCount = e.RoomTBLToUserTBLs.Count(r => r.Status == MainEntity_Status.IsWaiting),
                            LastMeet = e.MeetingTBLs.OrderByDescending(m => m.DateInsert).Select(m => (DateTime?)m.DateInsert).FirstOrDefault(),
                            SpentMinutesStr = e.RoomMetaTBLs.Where(m => m.Key == "spent_minutes").Select(m => m.Value).FirstOrDefault(),
                        })
                        .ToListAsync();

                    // Compute in memory
                    result = rooms.Select(room => {
                        int parsedSpent = !string.IsNullOrEmpty(room.SpentMinutesStr) && int.TryParse(room.SpentMinutesStr, out var sm) ? sm : 0;

                        return new DTO.Models.MiniRoomJSON
                        {
                            RoomID = room.FriendlyID,
                            IsSubscribed = room.IsSubscribed,
                            Title = room.Title,
                            Created = room.DateInsert,
                            Type = (int)room.Type,
                            Status = (int)room.Status,
                            Owner = new MiniUserJSON
                            {
                                UID = room.OwnerTBL.UUID,
                                Username = room.OwnerTBL.Username,
                                Fullname = room.OwnerTBL.GetName()
                            },
                            LastMeet = room.LastMeet,
                            SpentMinutes = parsedSpent,
                            NextMeet = room.plan.Where(e => ((int)e.Status == 100 || (int)e.Status == 250) && (int)e.Type != -400 && e.Type != MainEntity_Types.PLAN_DELETED && e.StartDate > DateTime.UtcNow).OrderBy(e => e.StartDate).Select(e => e.StartDate).FirstOrDefault(),
                            Avatar = room.Avatar,
                            IsAdmin = room.isAdmin,
                            WaitingMembersCount = room.WaitingMembersCount,
                            PlanJSONs = room.plan.Where(r => ((int)r.Status == 100 || (int)r.Status == 250) && (int)r.Type != -400 && r.Type != MainEntity_Types.PLAN_DELETED).Any() ? room.plan.Where(r => ((int)r.Status == 100 || (int)r.Status == 250) && (int)r.Type != -400 && r.Type != MainEntity_Types.PLAN_DELETED).Select(r => new MiniPlanJSON
                            {
                                Id = r.ID,
                                StartAt = r.StartDate.HasValue ? DateTime.SpecifyKind(r.StartDate.Value, DateTimeKind.Utc) : null,
                                Teacher = r.Teachers,
                                Dabir = r.Dabir,
                                Title = r.Title,
                                Type = (int)r.Type,
                                Status = (int)r.Status
                            }).ToList() : [],
                        };
                    }).OrderByDescending(e => e.NextMeet).ThenBy(e => e.LastMeet).ToList();
                    // Store in cache (with error protection)
                    if (message.UseCache)
                    {
                        try
                        {
                            var cacheOptions = new MemoryCacheEntryOptions()
                                .SetAbsoluteExpiration(TimeSpan.FromMinutes(10))
                                .SetSlidingExpiration(TimeSpan.FromMinutes(5))
                                .SetPriority(CacheItemPriority.Normal);

                            _cache.Set(cacheKey, result, cacheOptions);
                        }
                        catch (Exception cacheWriteEx)
                        {
                            // If cache write fails (e.g., memory full), log and continue
                            Statics.Log("GetRooms_CacheWrite", cacheWriteEx);
                        }
                    }

                }

                outputPort.Handle(new GenericResponse<GetRoomsResponse>(new GetRoomsResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = result
                }));
            }
            catch (Exception e)
            {
                Console.WriteLine(e.Message);
                Statics.Log("GetRooms", e);
                // Optionally, you can still return an error response via outputPort
                // outputPort.Handle(new GenericResponse<GetRoomsResponse> { Status = 500, Message = "Internal error" });
            }
        }
    }
    #endregion

    #region GetRoomsPublic
    public class GetRoomsPublicUseCase : IGetRoomsPublicUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IMemoryCache _cache { get; }

        public GetRoomsPublicUseCase(IDBContext repository,
            IMemoryCache _cache,
            IConfiguration configuration)
        {
            _db = repository;
            this._cache = _cache;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(GetRoomsPublicRequest message,
        IOutPutPort<GenericResponse<GetRoomsPublicResponse>> outputPort)
        {
            try
            {
                if (!string.IsNullOrEmpty(message.UserName) && !message.UserName.StartsWith("@"))
                {
                    throw new Exception("user must start with @");
                }
                if (!string.IsNullOrEmpty(message.UserName))
                    message.UserName = message.UserName.Replace("@", "");

                // ساخت کلید کش بر اساس پارامترهای ورودی
                var cacheKey = $"GetRoomsPublic_{message.Query ?? "null"}_{message.UserName ?? "null"}";

                // تلاش برای گرفتن از کش
                if (!_cache.TryGetValue(cacheKey, out List<DTO.Models.MiniRoomJSON> result))
                {
                    // تنظیمات کش
                    var cacheEntryOptions = new MemoryCacheEntryOptions()
                        .SetSlidingExpiration(TimeSpan.FromDays(1)) // 5 دقیقه کش با اسلایدینگ
                        .SetAbsoluteExpiration(TimeSpan.FromDays(2)) // حداکثر 30 دقیقه
                        .SetPriority(CacheItemPriority.High) // اولویت بالا
                        .AddExpirationToken(new CancellationChangeToken(new CancellationTokenSource(TimeSpan.FromMinutes(30)).Token));

                    // گرفتن از دیتابیس
                    var rooms = await _db.RoomTBLs
                        .Where(e => e.Status != MainEntity_Status.Delete &&
                            (string.IsNullOrEmpty(message.Query) || e.Title.Contains(message.Query)) &&
                            e.IsPublicRoom &&
                            ((message.UserName != null && message.UserName == e.OwnerTBL.Username) || (string.IsNullOrEmpty(message.UserName)))
                        )
                        .AsSplitQuery()
                        .Select(e => new
                        {
                            e.FriendlyID,
                            e.IsSubscribed,
                            e.Avatar,
                            e.Title,
                            e.DateInsert,
                            e.Type,
                            e.Status,
                            plan = e.RoomTBLPlanTBLs.Where(p => (int)p.Status != -400 && (int)p.Type != -400 && p.Type != MainEntity_Types.PLAN_DELETED).OrderBy(p => p.StartDate).ToList(),
                            e.OwnerTBL,
                            SpentMinutesStr = e.RoomMetaTBLs.Where(m => m.Key == "spent_minutes").Select(m => m.Value).FirstOrDefault(),
                            Meetings = e.MeetingTBLs.Select(m => new
                            {
                                m.ID,
                                m.DateInsert,
                                m.Title,
                                //Participants = m.UserTBLToMeetingTBLs.Select(um => new
                                //{
                                //    um.UserNickName,
                                //    um.UserTBL.UUID,
                                //    um.UserTBL.Email,
                                //    um.UserTBL.NationalCode,
                                //    um.UserTBL.PhoneNumber,
                                //    um.UserTBL.Type
                                //})
                            })
                        })
                        .ToListAsync();

                    result = rooms.Select(room => new DTO.Models.MiniRoomJSON
                    {
                        RoomID = room.FriendlyID,
                        IsSubscribed = room.IsSubscribed,
                        Title = room.Title,
                        Created = room.DateInsert,
                        Avatar = room.Avatar,
                        LastMeet = room.Meetings
                            .OrderByDescending(m => m.DateInsert)
                            .FirstOrDefault()?.DateInsert ?? room.DateInsert,
                        SpentMinutes = !string.IsNullOrEmpty(room.SpentMinutesStr) && int.TryParse(room.SpentMinutesStr, out var sm) ? sm : 0,
                        //Count = room.Meetings.Count(m => m.Participants
                        //    .Count(p => p.Type != MainEntity_Types.USER_TEACHER) > 1),
                        NextMeet = room.plan.Where(e => (int)e.Status != -400 && (int)e.Type != -400 && e.Type != MainEntity_Types.PLAN_DELETED && e.StartDate > DateTime.UtcNow).OrderBy(e => e.StartDate).Select(e => e.StartDate).FirstOrDefault(),
                        Type = (int)room.Type,
                        Status = (int)room.Status,
                        Owner = new MiniUserJSON
                        {
                            UID = room.OwnerTBL.UUID,
                            Fullname = room.OwnerTBL.Firstname,
                            Username = room.OwnerTBL.Username
                        },
                        //CountTeacher = room.Meetings
                        //    .SelectMany(m => m.Participants)
                        //    .Where(p => p.Type == MainEntity_Types.USER_TEACHER)
                        //    .Select(p => p.UUID ?? p.Email ?? p.NationalCode ?? p.PhoneNumber ?? p.UserNickName)
                        //    .Where(k => !string.IsNullOrWhiteSpace(k))
                        //    .Distinct()
                        //    .Count(),
                        LatestTitle = room.Meetings != null && room.Meetings.Count() > 0
                            ? room.Meetings.OrderByDescending(e => e.ID).First().Title
                            : "",
                        NextPlan = room.plan.Where(e => e.StartDate > DateTime.UtcNow).OrderBy(e => e.StartDate).Select(e => new MiniPlanJSON
                        {
                            Dabir = e.Dabir,
                            Id = e.ID,
                            StartAt = e.StartDate,
                            Title = e.Title,
                            Teacher = e.Teachers
                        }).FirstOrDefault(),
                        //CountPartis = room.Meetings
                        //    .SelectMany(m => m.Participants)
                        //    .Where(p => p.Type != MainEntity_Types.USER_TEACHER)
                        //    .SelectMany(p => new[]
                        //    {
                        //p.UUID?.Trim().ToLower(),
                        //p.UserNickName?.Trim().ToLower(),
                        //p.Email?.Trim().ToLower(),
                        //p.NationalCode?.Trim(),
                        //p.PhoneNumber?.Trim()
                        //    })
                        //    .Where(k => !string.IsNullOrWhiteSpace(k))
                        //    .Distinct()
                        //    .Count()
                    }).OrderBy(e => e.NextMeet == null ? 1 : 0).ThenBy(e => e.NextMeet).ThenBy(e => e.LastMeet).ToList();

                    // ذخیره در کش
                    _cache.Set(cacheKey, result, cacheEntryOptions);
                }
                else
                {
                    // برای دیباگ - لاگ اینکه از کش دریافت شده
                    Console.WriteLine($"Cache hit for key: {cacheKey}");
                }

                outputPort.Handle(new GenericResponse<GetRoomsPublicResponse>(new GetRoomsPublicResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = result
                }));
            }
            catch (Exception e)
            {
                Console.WriteLine(e.Message);
                Statics.Log("GetRoomsPublic", e);

                // در صورت خطا، پاسخ خطا برگردانید
                outputPort.Handle(new GenericResponse<GetRoomsPublicResponse>(new GetRoomsPublicResponse
                {
                    Message = "خطا در دریافت اطلاعات",
                    Status = 500,
                    Data = null
                }));
            }
        }
    }
    #endregion

    #region GetRoomByFriendlyID
    public class GetRoomByFriendlyIDUseCase : IGetRoomByFriendlyIDUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;

        public GetRoomByFriendlyIDUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(GetRoomByFriendlyIDRequest message,
            IOutPutPort<GenericResponse<GetRoomByFriendlyIDResponse>> outputPort)
        {
            long id = 0;
            string uuid = "";
            try
            {
                if (message.GeneralHeaders?.UserTBL?.ID != null)
                {
                    id = message.GeneralHeaders.UserTBL.ID;
                    uuid = message.GeneralHeaders.UserTBL.UUID;
                }
            }
            catch (Exception e) { }
            var roomQuery = _db.RoomTBLs.Where(e => e.FriendlyID == message.Query).Include(e=>e.RoomTBLToUserTBLs).Include(e => e.OwnerTBL).Include(e => e.RoomTBLPlanTBLs.OrderBy(e => e.StartDate)).Include(e => e.RoomMetaTBLs);
            var userSub = id > 0 ? roomQuery.SelectMany(r => r.RoomTBLToUserTBLs).FirstOrDefault(r => r.UUIDParticipatorTBL == uuid) : null;
            var roomData = roomQuery.Select(e => new DTO.Models.MiniRoomJSON
            {
                RoomID = e.FriendlyID,
                IsSubscribed= e.IsSubscribed,
                Title = e.Title,
                IsAdmin = e.IDOwnerTBL == id || e.RoomTBLToUserTBLs.Any(r => r.UUIDParticipatorTBL == uuid && r.Type==MainEntity_Types.ROOMTOUSER_ADMIN),
                Type = (int)e.Type,
                Status = (int)e.Status,
                NextMeet = e.RoomTBLPlanTBLs.Where(p => (int)p.Status != -400 && (int)p.Type != -400 && p.Type != MainEntity_Types.PLAN_DELETED && p.StartDate > DateTime.UtcNow).OrderBy(p => p.StartDate).Select(p => p.StartDate).FirstOrDefault(),
                LatestTitle = e.RoomTBLPlanTBLs.Where(p => (int)p.Status != -400 && (int)p.Type != -400 && p.Type != MainEntity_Types.PLAN_DELETED && p.StartDate > DateTime.UtcNow).OrderBy(p => p.StartDate).Select(p => p.Title).FirstOrDefault() ?? "",
                Avatar = e.Avatar,
                Logo = e.Logo,
                CoverImage = e.RoomMetaTBLs.Where(m => m.Key == "image_cover" && m.Status == MainEntity_Status.Enabled).Select(m => m.Value).FirstOrDefault(),
                NextPlan = e.RoomTBLPlanTBLs.Where(p => (int)p.Status != -400 && (int)p.Type != -400 && p.Type != MainEntity_Types.PLAN_DELETED && p.StartDate > DateTime.UtcNow).OrderBy(p => p.StartDate).Select(p => new MiniPlanJSON
                {
                    Dabir = p.Dabir,
                    Id = p.ID,
                    StartAt = p.StartDate.HasValue ? DateTime.SpecifyKind(p.StartDate.Value, DateTimeKind.Utc) : null,
                    Title = p.Title,
                    Teacher = p.Teachers,
                    Type = (int)p.Type,
                    Status = (int)p.Status
                }).FirstOrDefault(),

                Owner = new MiniUserJSON
                {
                    Fullname = e.OwnerTBL.GetName(),
                    Username = e.OwnerTBL.Username,
                },
            }).FirstOrDefault();

            if (roomData != null)
            {
                var spentStr = _db.RoomMetaTBLs
                    .Where(m => m.RoomTBL.FriendlyID == message.Query && m.Key == "spent_minutes" && m.Status == MainEntity_Status.Enabled)
                    .Select(m => m.Value)
                    .FirstOrDefault();
                if (!string.IsNullOrEmpty(spentStr) && int.TryParse(spentStr, out var sm))
                {
                    roomData.SpentMinutes = sm;
                }
            }

            outputPort.Handle(new GenericResponse<GetRoomByFriendlyIDResponse>(new GetRoomByFriendlyIDResponse
            {
                Message = "ok",
                Status = 200,
                IsSubscribedByUser = userSub != null,
                SubscriptionStatus = userSub != null ? (int)userSub.Status : (int?)null,
                Data = roomData
            }));

        }
    }
    #endregion

    #region GetLives
    public class GetLivesUseCase : IGetLivesUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        public GetLivesUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
        }


        public async Task handleAsync(GetLivesRequest message,
            IOutPutPort<GenericResponse<GetLivesResponse>> outputPort)
        {
            UserTBL user = new UserTBL
            {
                ID = 0
            };
            if (message.GeneralHeaders?.UserTBL?.ID != null)
            {
                user = message.GeneralHeaders.UserTBL;
            }


            var meets = await IBBBGetMeetings.Request(message, user);
            foreach (var m in meets)
            {
                var r = _db.RoomTBLs.FirstOrDefault(e => e.BBB_MeetID == m.BBB_MeetID || e.FriendlyID == m.RoomID);
                if (r != null)
                {
                    m.RoomID = r.FriendlyID;

                    // واکشی آخرین جلسه فعال برای انطباق موضوع جلسه با plantbl
                    var activeMeet = _db.MeetingTBLs
                        .Include(x => x.RoomTBLPlanTBL)
                        .Where(x => (x.RoomFriendlyID == r.FriendlyID || (x.RoomTBL != null && x.RoomTBL.FriendlyID == r.FriendlyID) || x.MeetID == m.BBB_MeetID) &&
                                    x.DateInsert >= DateTime.UtcNow.AddHours(-12))
                        .OrderByDescending(x => x.ID)
                        .FirstOrDefault();

                    if (activeMeet != null)
                    {
                        if (!string.IsNullOrWhiteSpace(activeMeet.Title))
                        {
                            m.Title = activeMeet.Title;
                        }
                        else if (activeMeet.RoomTBLPlanTBL != null && !string.IsNullOrWhiteSpace(activeMeet.RoomTBLPlanTBL.Title))
                        {
                            m.Title = activeMeet.RoomTBLPlanTBL.Title;
                        }
                    }
                }
            }
            //var r = await IBBBGetMeetings.GetRecordingsByMeetingId("1khe4quugbx7ziilyojrvapwebknxbn1jydcjozl");

            //var resp = IScpUploader.ExecuteRemoteCommand("ls -lht");

            outputPort.Handle(new GenericResponse<GetLivesResponse>(new GetLivesResponse
            {
                Message = "ok",
                Status = 200,
                Data = meets.Select(e => new MiniRoomJSON
                {
                    RoomID = e.RoomID,
                    Title = e.Title,
                    Created = e.Created,
                    BBB_MeetID = e.BBB_MeetID,
                    CountPartis = e.CountPartis,

                }).ToList()
            }));

        }
    }
    #endregion

    #region GetLivesOfProfile
    public class GetLivesOfProfileUseCase : IGetLivesOfProfileUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        public GetLivesOfProfileUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
        }


        public async Task handleAsync(GetLivesOfProfileRequest message,
            IOutPutPort<GenericResponse<GetLivesOfProfileResponse>> outputPort)
        {
            UserTBL user = new UserTBL
            {
                ID = 0
            };
            if (message.GeneralHeaders?.UserTBL?.ID != null)
            {
                user = message.GeneralHeaders.UserTBL;
            }
            if (!await _db.UserTBLs.AnyAsync(e => e.Username == message.Username))
            {
                outputPort.Handle(new GenericResponse<GetLivesOfProfileResponse>(new GetLivesOfProfileResponse
                {
                    Message = "نام کاربری یافت نشد",
                    Status = 404,
                    Data = null
                }));

                return;
            }
            var puser = await _db.UserTBLs.FirstOrDefaultAsync(e => e.Username == message.Username);

            var meets = await IBBBGetMeetings.Request(message, puser, user);
            foreach (var m in meets)
            {
                var r = _db.RoomTBLs.First(e => e.BBB_MeetID == m.BBB_MeetID);
                m.RoomID = r.FriendlyID;
            }
            //var r = await IBBBGetMeetings.GetRecordingsByMeetingId("1khe4quugbx7ziilyojrvapwebknxbn1jydcjozl");

            //var resp = IScpUploader.ExecuteRemoteCommand("ls -lht");

            outputPort.Handle(new GenericResponse<GetLivesOfProfileResponse>(new GetLivesOfProfileResponse
            {
                Message = "ok",
                Status = 200,
                Data = meets.Select(e => new MiniRoomJSON
                {
                    RoomID = e.RoomID,
                    Title = e.Title,
                    Created = e.Created,
                    BBB_MeetID = e.BBB_MeetID,
                    CountPartis = e.CountPartis,

                }).ToList()
            }));

        }
    }
    #endregion

    #region GetLivesPublic
    public class GetLivesPublicUseCase : IGetLivesPublicUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        public GetLivesPublicUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
        }


        public async Task handleAsync(GetLivesPublicRequest message,
            IOutPutPort<GenericResponse<GetLivesPublicResponse>> outputPort)
        {

            var meets = await IBBBGetMeetings.Request(message);
            foreach (var m in meets)
            {
                var r = _db.RoomTBLs.FirstOrDefault(e => e.BBB_MeetID == m.BBB_MeetID || e.FriendlyID == m.RoomID);
                if (r != null)
                {
                    m.RoomID = r.FriendlyID;

                    // واکشی آخرین جلسه فعال برای انطباق موضوع جلسه با plantbl
                    var activeMeet = _db.MeetingTBLs
                        .Include(x => x.RoomTBLPlanTBL)
                        .Where(x => (x.RoomFriendlyID == r.FriendlyID || (x.RoomTBL != null && x.RoomTBL.FriendlyID == r.FriendlyID) || x.MeetID == m.BBB_MeetID) &&
                                    x.DateInsert >= DateTime.UtcNow.AddHours(-12))
                        .OrderByDescending(x => x.ID)
                        .FirstOrDefault();

                    if (activeMeet != null)
                    {
                        if (!string.IsNullOrWhiteSpace(activeMeet.Title))
                        {
                            m.Title = activeMeet.Title;
                        }
                        else if (activeMeet.RoomTBLPlanTBL != null && !string.IsNullOrWhiteSpace(activeMeet.RoomTBLPlanTBL.Title))
                        {
                            m.Title = activeMeet.RoomTBLPlanTBL.Title;
                        }
                    }
                }
            }
            //var r = await IBBBGetMeetings.GetRecordingsByMeetingId("1khe4quugbx7ziilyojrvapwebknxbn1jydcjozl");

            //var resp = IScpUploader.ExecuteRemoteCommand("ls -lht");


            outputPort.Handle(new GenericResponse<GetLivesPublicResponse>(new GetLivesPublicResponse
            {
                Message = "ok",
                Status = 200,
                IsLive = meets.Any(),
                Data = meets.Select(e => new MiniRoomJSON
                {
                    RoomID = e.RoomID,
                    Title = e.Title,
                    Created = e.Created,
                    BBB_MeetID = e.BBB_MeetID,
                    CountPartis = e.CountPartis,
                }).ToList()
            }));

        }
    }
    #endregion

    #region GetLiveWithID
    public class GetLiveWithIDUseCase : IGetLiveWithIDUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        public GetLiveWithIDUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
        }


        public async Task handleAsync(GetLiveWithIDRequest message,
            IOutPutPort<GenericResponse<GetLiveWithIDResponse>> outputPort)
        {
            var meets = await IBBBGetMeetings.Request(message);
            foreach (var m in meets)
            {
                var r = _db.RoomTBLs.FirstOrDefault(e => e.BBB_MeetID == m.BBB_MeetID || e.FriendlyID == m.RoomID);
                if (r != null)
                {
                    m.RoomID = r.FriendlyID;

                    // واکشی آخرین جلسه فعال برای انطباق موضوع جلسه با plantbl
                    var activeMeet = _db.MeetingTBLs
                        .Include(x => x.RoomTBLPlanTBL)
                        .Where(x => (x.RoomFriendlyID == r.FriendlyID || (x.RoomTBL != null && x.RoomTBL.FriendlyID == r.FriendlyID) || x.MeetID == m.BBB_MeetID) &&
                                    x.DateInsert >= DateTime.UtcNow.AddHours(-12))
                        .OrderByDescending(x => x.ID)
                        .FirstOrDefault();

                    if (activeMeet != null)
                    {
                        if (!string.IsNullOrWhiteSpace(activeMeet.Title))
                        {
                            m.Title = activeMeet.Title;
                        }
                        else if (activeMeet.RoomTBLPlanTBL != null && !string.IsNullOrWhiteSpace(activeMeet.RoomTBLPlanTBL.Title))
                        {
                            m.Title = activeMeet.RoomTBLPlanTBL.Title;
                        }
                    }
                }
            }
            //var r = await IBBBGetMeetings.GetRecordingsByMeetingId("1khe4quugbx7ziilyojrvapwebknxbn1jydcjozl");

            //var resp = IScpUploader.ExecuteRemoteCommand("ls -lht");


            outputPort.Handle(new GenericResponse<GetLiveWithIDResponse>(new GetLiveWithIDResponse
            {
                Message = "ok",
                Status = 200,
                Data = meets.Select(e => new MiniRoomJSON
                {
                    RoomID = e.RoomID,
                    Title = e.Title,
                    Created = e.Created,
                    BBB_MeetID = e.BBB_MeetID,
                    CountPartis = e.CountPartis,
                }).ToList()
            }));

        }
    }
    #endregion

    #region GetRoomCalendarActivity
    public class GetRoomCalendarActivityUseCase : IGetRoomCalendarActivityUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        public GetRoomCalendarActivityUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
        }


        public async Task handleAsync(GetRoomCalendarActivityRequest message,
            IOutPutPort<GenericResponse<GetRoomCalendarActivityResponse>> outputPort)
        {
            if (!message.GeneralHeaders.UserTBL.VerifyUserPermissions("create_meeting"))
            {
                outputPort.Handle(new GenericResponse<GetRoomCalendarActivityResponse>(new GetRoomCalendarActivityResponse
                {
                    Message = "دسترسی ندارید",
                    Status = 400
                }));
                return;
            }
            if (!_db.RoomTBLs
                .Any(e => e.IDOwnerTBL == message.GeneralHeaders.UserTBL.ID && e.FriendlyID == message.FriendlyID ||
                (message.GeneralHeaders.UserTBL.Type == MainEntity_Types.USER_ADMINSTRATOR)))
            {
                outputPort.Handle(new GenericResponse<GetRoomCalendarActivityResponse>(new GetRoomCalendarActivityResponse
                {
                    Message = "دسترسی ندارید",
                    Status = 400
                }));
                return;
            }
            //var room = _db.RoomTBLs.Where(e => e.FriendlyID == message.FriendlyID)
            //    .Include(e => e.MeetingTBLs).ThenInclude(e => e.UserTBLToMeetingTBLs).ThenInclude(e => e.CertificateTBL)
            //    .Include(e => e.MeetingTBLs).ThenInclude(e => e.UserTBLToMeetingTBLs).ThenInclude(e => e.MeetQuestionTBLs)
            //    .Include(e => e.MeetingTBLs).ThenInclude(e => e.UserTBLToMeetingTBLs).ThenInclude(e => e.MeetCommentTBLs)
            //    .Include(e => e.MeetingTBLs).ThenInclude(e => e.UserTBLToMeetingTBLs).ThenInclude(e => e.UserTBL)
            //    .Include(e => e.MeetingTBLs).ThenInclude(e => e.UserTBLToMeetingTBLs).ThenInclude(e => e.UserTBLToMeetingTBLLogs)
            //    .Include(e => e.RoomTBLPlanTBLs)
            //    .Include(e => e.OwnerTBL)
            //    .First();


            string month = message.Month;
            int year = message.Year;
            outputPort.Handle(new GenericResponse<GetRoomCalendarActivityResponse>(new GetRoomCalendarActivityResponse
            {
                Message = "ok",
                Status = 200,
                Data = GetRoomCalendarActivities(message.FriendlyID, month, year)
            }));

        }
        public List<MiniCalendarActivity> GetRoomCalendarActivities(string friendlyId, string month, int year)
        {
            try
            {
                // 1. فقط ID جلسات مورد نیاز را بگیر (بدون Include)
                var filteredMeetingIds = _db.MeetingTBLs
                    .Where(m => m.RoomTBL.FriendlyID == friendlyId &&
                                m.JalaliDate.Contains(month) &&
                                m.JalaliDate.Contains(year.ToString()) &&
                                m.UserTBLToMeetingTBLs.Count(r =>
                                    r.Type != MainEntity_Types.USER_TEACHER &&
                                    r.Type != MainEntity_Types.USER_DABIR) > 1)
                    .Select(m => m.ID)
                    .ToList();

                if (!filteredMeetingIds.Any())
                    return new List<MiniCalendarActivity>();

                // 2. اطلاعات Room را سبک بگیر (فقط فیلدهای مورد نیاز)
                var roomInfo = _db.RoomTBLs
                    .Where(e => e.FriendlyID == friendlyId)
                    .Select(e => new
                    {
                        e.FriendlyID,
                        e.IsSubscribed,
                        e.Title,
                        e.BBB_MeetID,
                        e.Avatar,
                        e.DateInsert,
                        MeetingCount = e.MeetingTBLs.Count,
                        WaitingMembersCount = e.RoomTBLToUserTBLs.Count(r => r.Status == MainEntity_Status.IsWaiting)
                    })
                    .First();

                if (roomInfo == null) return new List<MiniCalendarActivity>();

                // 3. اطلاعات جلسات را با یک کوئری بهینه بگیر
                var meetingsData = _db.MeetingTBLs
                    .Where(m => filteredMeetingIds.Contains(m.ID))
                    .Select(m => new
                    {
                        m.ID,
                        m.MeetID,
                        m.JWT,
                        m.Title,
                        m.JalaliDate,
                        m.DateInsert,
                        m.Status,
                        m.Creator,
                        // شمارش تعداد شرکت‌کنندگان (بدون لود کردن لیست)
                        PartiCount = m.UserTBLToMeetingTBLs.Count,
                        // فقط اطلاعات Teacher (بدون Include اضافی)
                        Teachers = m.UserTBLToMeetingTBLs
                            .Where(u => u.Type == MainEntity_Types.USER_TEACHER && u.UserTBL != null)
                            .Select(u => new
                            {
                                u.ID,
                                u.UserTBL.UUID,
                                UserNickName = u.UserNickName,
                                u.UserTBL.Username,
                                u.UserTBL.Email
                            })
                            .ToList(),
                        // اطلاعات Creator
                        CreatorInfo = m.Creator != null ? new
                        {
                            m.Creator.ID,
                            m.Creator.UUID,
                            m.Creator.Firstname
                        } : null
                    })
                    .ToList();

                // 4. ساخت MiniRoomJSON
                var miniRoom = new MiniRoomJSON
                {
                    RoomID = roomInfo.FriendlyID,
                    IsSubscribed = roomInfo.IsSubscribed,
                    Title = roomInfo.Title,
                    IsAdmin = false,
                    BBB_MeetID = roomInfo.BBB_MeetID,
                    Avatar = roomInfo.Avatar,
                    Created = roomInfo.DateInsert,
                    Count = roomInfo.MeetingCount,
                    WaitingMembersCount = roomInfo.WaitingMembersCount
                };

                // 5. تبدیل به MeetJSON
                var allMeets = meetingsData.Select(meeting => new MeetJSON
                {
                    MeetID = meeting.MeetID,
                    JWT = new JWTTokenJSON { Token = meeting.JWT },
                    Title = meeting.Title,
                    JalaliDate = meeting.JalaliDate,
                    StartedTime = meeting.DateInsert.ToString("HH:mm"),
                    Status = meeting.Status == MainEntity_Status.MEETING_LIVE ? "live" : "end",
                    CountPartis = meeting.PartiCount,
                    JoinUrl = $"/meeting/join/{meeting.MeetID}",
                    Room = miniRoom,
                    Teacher = meeting.Teachers.Any() ? meeting.Teachers.Select(t => new MiniUserJSON
                    {
                        ID = t.ID,
                        UID = t.UUID,
                        Fullname = t.UserNickName,
                        Username = t.Username,
                        Email = t.Email
                    }).ToList() : new List<MiniUserJSON>(),
                    Creator = meeting.CreatorInfo != null ? new MiniUserJSON
                    {
                        ID = meeting.CreatorInfo.ID,
                        UID = meeting.CreatorInfo.UUID,
                        Fullname = $"{meeting.CreatorInfo.Firstname}",
                    } : null
                }).ToList();

                // 6. گروه‌بندی بر اساس سال و ماه
                var calendarGroups = allMeets
                    .GroupBy(meet =>
                    {
                        var parts = meet.JalaliDate.Split('-');
                        if (parts.Length == 3 && int.TryParse(parts[0], out int y))
                        {
                            int m = ConvertPersianMonthNameToNumber(parts[1]);
                            if (m > 0)
                                return new { Year = y, Month = m - 1 };
                        }
                        return new { Year = 0, Month = -1 };
                    })
                    .Where(g => g.Key.Year > 0 && g.Key.Month >= 0)
                    .Select(g => new MiniCalendarActivity
                    {
                        Year = g.Key.Year,
                        Month = g.Key.Month,
                        Activities = g.GroupBy(m => ExtractDayFromJalaliDate(m.JalaliDate))
                                      .Select(dayGroup => new ActivityItem
                                      {
                                          Day = dayGroup.Key,
                                          Count = dayGroup.Count(),
                                          MeetJSONs = dayGroup.ToList()
                                      })
                                      .OrderBy(a => a.Day)
                                      .ToList()
                    })
                    .OrderBy(c => c.Year)
                    .ThenBy(c => c.Month)
                    .ToList();

                return calendarGroups;
            }
            catch (Exception e)
            {
                Console.WriteLine(e.Message);
                return new List<MiniCalendarActivity>();
            }
        }

        // توابع کمکی
        private int ConvertPersianMonthNameToNumber(string monthName)
        {
            switch (monthName)
            {
                case "فروردین": return 1;
                case "اردیبهشت": return 2;
                case "خرداد": return 3;
                case "تیر": return 4;
                case "مرداد": return 5;
                case "شهریور": return 6;
                case "مهر": return 7;
                case "آبان": return 8;
                case "آذر": return 9;
                case "دی": return 10;
                case "بهمن": return 11;
                case "اسفند": return 12;
                default: return 0;
            }
        }

        private int ExtractDayFromJalaliDate(string jalaliDate)
        {
            if (string.IsNullOrEmpty(jalaliDate)) return 0;
            var parts = jalaliDate.Split('-');
            if (parts.Length == 3 && int.TryParse(parts[2], out int day))
                return day;
            return 0;
        }



    }
    #endregion

    #region GetMeetingURL
    public class GetMeetingURLUseCase : IGetMeetingURLUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        public GetMeetingURLUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
        }

        public async Task handleAsync(GetMeetingURLRequest message,
            IOutPutPort<GenericResponse<GetMeetingURLResponse>> outputPort)
        {
            try
            {

                string userid = message.NationalCode;
                string uuid = "";
                string vc2Token = "";
                if (message.GeneralHeaders?.UserTBL != null)
                {
                    userid = message.GeneralHeaders.UserTBL.UUID;
                    vc2Token = message.GeneralHeaders.JWTUserToken;
                }
                else if (!string.IsNullOrEmpty(message.GeneralHeaders?.BBBUserToken))
                {
                    userid = message.GeneralHeaders.BBBUserToken;
                    if (userid == null)
                        userid = "userVc2-Anonymous_" + Statics.GenerateSecretKey(32);

                }
                else
                {
                    userid = message.GeneralHeaders.BBBUserToken;
                    if (userid == null)
                        userid = "userVc2-Anonymous_" + Statics.GenerateSecretKey(32);
                }
                if (userid == "undefined")
                {
                    outputPort.Handle(new GenericResponse<GetMeetingURLResponse>(new GetMeetingURLResponse
                    {
                        Message = "خطایی رخ داد. لطفا صفحه را ریلود کنید و دوباره تلاش کنید!",
                        Status = 500,
                        Link = null
                    }));
                    return;
                }
                bool modir = false;
                if (message.AsModerator)
                {
                    if (message.GeneralHeaders?.UserTBL?.ID != null)
                    {
                        if (_db.RoomTBLs.Any(e => e.FriendlyID == message.MeetiID && e.IDOwnerTBL == message.GeneralHeaders.UserTBL.ID ||
                        e.RoomTBLToUserTBLs.Any(r => r.ParticipatorTBL.ID == message.GeneralHeaders.UserTBL.ID && r.Type == MainEntity_Types.ROOMTOUSER_ADMIN)))
                        {
                            modir = true;
                        }
                        if (message.GeneralHeaders.UserTBL.VerifyUserPermissions("create_rooms_for_others"))
                        {
                            modir = true;
                        }
                    }
                }

                var listmeet = await IBBBGetMeetings.RequestAll(new GetLivesRequest
                {
                    GeneralHeaders = message.GeneralHeaders,
                    AllowedGUID = message.AllowedGUID,
                    Email = message.Email,
                    ExtId = message.ExtId,
                    UUID = message.UUID
                });
                listmeet.ForEach(e => e.RoomID = _db.MeetingTBLs.Any(r => r.MeetID.EndsWith(e.RoomID)) ? _db.MeetingTBLs.FirstOrDefault(r => r.MeetID.EndsWith(e.RoomID)).RoomFriendlyID : e.RoomID);
                var r = _db.RoomTBLs.Where(e => e.FriendlyID == message.MeetiID).First();
                var meet = _db.MeetingTBLs.Where(e => e.RoomFriendlyID == message.MeetiID && Statics.MeetingRunning.Contains(e.Status)).OrderByDescending(e => e.ID)
                    .Include(e => e.RoomTBL).First();

                string meetid = r.BBB_MeetID;

                //var userMeet = new UserTBLToMeetingTBL
                //{
                //    NationalCode = message.NationalCode,
                //    Phone = message.PhoneNumber,
                //    UserNickName = message.FullName,
                //    IPList = new List<string> { message.GeneralHeaders.RequestedIP },
                //    UserMeetID="",
                //    MeetID= meet.MeetID,
                //    UUID=message.GeneralHeaders.BBBUserToken,

                //};

                var meets = await IBBBGetMeetings.GetJoinUrlAsync(meet, message.FullName, userid, message.NationalCode, message.PhoneNumber, vc2Token, modir, await _commonMethods.ReturnPassword(message.MeetiID, modir));
                if (userid != null)
                {
                    if (!_db.UserTBLToMeetingTBLs.Any(e => e.MeetID == meet.MeetID && e.UUID == userid))
                    {
                        if (!_db.UserTBLs.Any(e => e.UUID == userid))
                        {
                            _db.UserTBLs.Add(new UserTBL
                            {
                                UUID = userid,
                                ExtId = new List<string> { userid },
                                AllowedGUID = new List<Guid> { Guid.NewGuid() },
                                Type = MainEntity_Types.USER_VIEWER,
                                Status = MainEntity_Status.USER_ACTIVATED_BY_REQUEST_JOIN_MEET,
                            });
                            _db.SaveChanges();
                        }
                        var newUserMeet = new UserTBLToMeetingTBL
                        {
                            IsMember = true,
                            MeetID = meet.MeetID,
                            IPList = new List<string> { message.GeneralHeaders.RequestedIP },
                            IsRemoved = false,
                            IsCertificated = false,
                            NationalCode = message.NationalCode + "",
                            Phone = message.PhoneNumber + "",
                            UUID = userid,
                            Status = MainEntity_Status.USERMEET_REQUESTED,
                            Type = MainEntity_Types.Normal,
                            UserNickName = message.FullName,
                            UserMeetID = "-",
                        };
                        var u = _db.UserTBLs.FirstOrDefault(e => e.UUID == userid);
                        if (u != null)
                        {
                            if (u.AllowedGUID == null || !u.AllowedGUID.Any())
                            {
                                u.AddGuid(Guid.NewGuid());
                                _db.SaveChanges();
                            }
                            newUserMeet.TokenJWT = Statics.GenerateJWTUser(u, newUserMeet);
                        }
                        else
                        {
                            newUserMeet.TokenJWT = "";
                        }
                        _db.UserTBLToMeetingTBLs.Add(newUserMeet);
                        _db.SaveChanges();
                    }
                }
                outputPort.Handle(new GenericResponse<GetMeetingURLResponse>(new GetMeetingURLResponse
                {
                    Message = "ok",
                    Status = 200,
                    Link = meets
                }));
            }
            catch (Exception e)
            {
                Statics.Log("GetMeetingURL UsecAse", e);
                outputPort.Handle(new GenericResponse<GetMeetingURLResponse>(new GetMeetingURLResponse
                {
                    Message = "خطایی در ورود به جلسه رخ داده است",
                    Status = 400,
                }));
            }

        }
    }
    #endregion

    #region GuarantCertificate
    public class GuarantCertificateUseCase : IGuarantCertificateUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        public IWordService WordService { get; }
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader scpUploader { get; }
        public GuarantCertificateUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IWordService WordService,
            IScpUploader scpUploader,
            IWebHostEnvironment hosting
            )
        {
            this.hosting = hosting;
            _db = repository;
            this.scpUploader = scpUploader;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.WordService = WordService;
        }

        public async Task handleAsync(GuarantCertificateRequest message,
            IOutPutPort<GenericResponse<GuarantCertificateResponse>> outputPort)
        {
            try
            {
                var init = await _commonMethods.Initialize<GuarantCertificateRequest>(message);
                var user = init.Item1;
                var meet = init.Item2;
                Statics.Log("GuarantCertificateUseCase", "a");
                Statics.Log("GuarantCertificateUseCase", meet == null ? "null" : meet.MeetID);
                Statics.Log("GuarantCertificateUseCase", user == null ? "null" : user.UUID);

                var check = await _commonMethods.CheckGuaranteedUser(user, meet);
                if (!check.Item1)
                {
                    Statics.Log("GuarantCertificateUseCase", check.Item2);

                    outputPort.Handle(new GenericResponse<GuarantCertificateResponse>(new GuarantCertificateResponse
                    {
                        Message = check.Item2,
                        Status = 403,
                    }));
                    return;
                }
                var um = _db.UserTBLToMeetingTBLs.Where(e => e.MeetID == meet.MeetID && e.UUID == user.UUID).First();
                Statics.Log("GuarantCertificateUseCase", um.ID.ToString());

                CertificateTBL cert = null;
                if (_db.CertificateTBLs.Any(e => e.IDUserTBLToMeetingTBL == um.ID))
                {
                    cert = await _db.CertificateTBLs.Where(e => e.IDUserTBLToMeetingTBL == um.ID).FirstAsync();
                }
                else
                {

                    cert = new CertificateTBL
                    {
                        Status = MainEntity_Status.CERT_FULL,
                        Type = MainEntity_Types.CERT_NORMAL,
                        Title = "گواهینامه حضور در جلسه",
                        IDUserTBLToMeetingTBL = um.ID,

                        Validation = check.Item1
                    };
                    Statics.Log("GuarantCertificateUseCase", $"cert is {cert.IDUserTBLToMeetingTBL}");

                    _db.CertificateTBLs.Add(cert);
                    _db.SaveChanges();
                    Statics.Log("GuarantCertificateUseCase", $"cert added {cert.IDUserTBLToMeetingTBL}");

                }

                string role = "شرکت‌کننده";
                if (um.Role == "MODERATOR")
                {
                    role = "مدرس";
                }




                //var wwwroot = hosting.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
                //var fontPath = "IranNastaliq";
                //var inputFile = Path.Combine(wwwroot, "pdf", "sample.docx");
                //var bgpath = Path.Combine(wwwroot, "bg.png");
                //var outputPath = Path.Combine(wwwroot, "pdf", "certificates", $@"certif-{um.ID}.pdf");

                //var resultPath = WordService.CreateCertificatePdf(outputPath, fontPath, bgpath, um.UserNickName, meet.RoomTBL.Title, meet.Title,
                //        Statics.ConvertPersianMonthToNumber(meet.JalaliDate).Replace("-", "/"), role, um.ID.ToString());
                //cert.FileURL = "https://vc.hekmateislami.com/";
                //cert.FilePath = Path.Combine("pdf", "certificates", $"certif-{um.ID}.pdf");
                //scpUploader.UploadFile(outputPath);

                outputPort.Handle(new GenericResponse<GuarantCertificateResponse>(new GuarantCertificateResponse
                {
                    Message = $"ok",
                    Status = 200,
                    Number = um.ID
                }));
            }
            catch (Exception e)
            {

                Statics.Log("GuarantCertificateUseCase", e.Message);
                outputPort.Handle(new GenericResponse<GuarantCertificateResponse>(new GuarantCertificateResponse
                {
                    Message = e.Message + e.InnerException,
                    Status = 400,
                }));
                return;
            }
        }
    }
    #endregion

    #region GenerateCertificate
    public class GenerateCertificateUseCase : IGenerateCertificateUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        public IWordService WordService { get; }
        private IWebHostEnvironment _env;
        private IScpUploader scpUploader { get; }

        public GenerateCertificateUseCase(IDBContext repository,
            IConfiguration configuration, IWordService wordService,
            IWebHostEnvironment hosting,
            IScpUploader scpUploader

            )
        {
            _db = repository;
            _env = hosting;
            _commonMethods = new CommonMethods(configuration, repository, _env);
            WordService = wordService;
            this.scpUploader = scpUploader;
        }

        public async Task handleAsync(GenerateCertificateRequest message,
            IOutPutPort<GenericResponse<GenerateCertificateResponse>> outputPort)
        {
            try
            {


                var init = await _commonMethods.Initialize<GenerateCertificateRequest>(message);
                var user = init.Item1;
                var meet = init.Item2;
                var checkCert = await _commonMethods.CheckGuaranteedUser(user, meet);
                if (!checkCert.Item1)
                {
                    outputPort.Handle(new GenericResponse<GenerateCertificateResponse>(new GenerateCertificateResponse
                    {
                        Message = checkCert.Item2,
                        Status = 200,
                    }));
                    return;
                }
                Statics.Log("GenerateCertificateUseCase", "checkCert");
                var um = await _db.UserTBLToMeetingTBLs.Where(e => e.TokenJWT == message.GeneralHeaders.JWTMeetingUserToken && e.MeetID == meet.MeetID)
                    .Include(e => e.MeetingTBL).Include(e => e.UserTBLToMeetingTBLLogs).FirstOrDefaultAsync();
                if (um == null || string.IsNullOrEmpty(um.NationalCode))
                {
                    outputPort.Handle(new GenericResponse<GenerateCertificateResponse>(new GenerateCertificateResponse
                    {
                        Message = "شما نمیتوانید گواهینامه بگیرید چون کد ملی خود را هنگام ورود به جلسه وارد نکرده اید! " + um + um.ID + um.NationalCode,
                        Status = 403,
                    }));
                    return;
                }
                if (um == null || um.NationalCode != message.NationalCode)
                {
                    outputPort.Handle(new GenericResponse<GenerateCertificateResponse>(new GenerateCertificateResponse
                    {
                        Message = "کد ملی وارد شده با کد ملی ای که ورود زده اید مطابقت ندارد!",
                        Status = 403,
                    }));
                    return;
                }
                if (um == null || string.IsNullOrEmpty(um.Phone))
                {
                    outputPort.Handle(new GenericResponse<GenerateCertificateResponse>(new GenerateCertificateResponse
                    {
                        Message = "شما در هنگام ورود شماره موبایل خود را وارد نکرده اید!!",
                        Status = 403,
                    }));
                    return;
                }
                var timestay = _commonMethods.GetTimerStayUserInMeet(um, meet.EndDate.HasValue);
                if (timestay < meet.PresentMinutesToCert * 60)
                {
                    outputPort.Handle(new GenericResponse<GenerateCertificateResponse>(new GenerateCertificateResponse
                    {
                        Message = $"شما باید به میزان {meet.PresentMinutesToCert} دقیقه در جلسه حضور داشته باشید برای دریافت گواهینامه در حال که شما فقط {Math.Round(timestay / 60.0)} دقیقه حضور داشته اید!",
                        Status = 403,
                    }));
                    return;
                }

                if (um == null || string.IsNullOrEmpty(um.Phone))
                {
                    outputPort.Handle(new GenericResponse<GenerateCertificateResponse>(new GenerateCertificateResponse
                    {
                        Message = "شما در هنگام ورود شماره موبایل خود را وارد نکرده اید!!",
                        Status = 403,
                    }));
                    return;
                }
                string role = "شرکت‌کننده";
                if (um.Role == "MODERATOR")
                {
                    role = "ارائه دهنده";
                }
                if (!_db.CertificateTBLs.Any(e => e.IDUserTBLToMeetingTBL == um.ID))
                {
                    _db.CertificateTBLs.Add(new CertificateTBL
                    {
                        IDUserTBLToMeetingTBL = um.ID,
                        Status = MainEntity_Status.CERT_FULL,
                        Type = MainEntity_Types.CERT_NORMAL,
                        Title = "گواهینامه حضور در جلسه",

                        Validation = checkCert.Item1
                    });
                    _db.SaveChanges();
                    //Statics.Log("GenerateCertificateUseCase", $"{um.ID}");
                    //outputPort.Handle(new GenericResponse<GenerateCertificateResponse>(new GenerateCertificateResponse
                    //{
                    //    Message = "هنوز گواهینامه برای شما صادر نشده است!",
                    //    Status = 404,
                    //}));
                    //return;
                }
                var cert = await _db.CertificateTBLs.FirstOrDefaultAsync(e => e.IDUserTBLToMeetingTBL == um.ID);
                cert.NationalCode = message.NationalCode;
                cert.IsMale = message.Sex;


                if (!cert.Validation)
                {
                    outputPort.Handle(new GenericResponse<GenerateCertificateResponse>(new GenerateCertificateResponse
                    {
                        Message = "Not validate",
                        Status = 403,
                    }));
                    return;
                }
                var wwwroot = _env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
                var fontPath = "IranNastaliq";
                var bgpath = Path.Combine(wwwroot, "bg.png");
                var outputPath = Path.Combine(wwwroot, "pdf", "certificates", $@"certif-{um.ID}.pdf");



                var resultPath = WordService.CreateCertificatePdf(outputPath, fontPath, bgpath, um.UserNickName, message.Sex, message.NationalCode,
                    meet.RoomTBL.Title, meet.Title, Statics.ConvertPersianMonthToNumber(meet.JalaliDate).Replace("-", "/"),
                    role, um.ID.ToString());

                cert.FileURL = "https://vc.hekmateislami.com/";

                //string compressedPath = PdfCompressor.CompressPdf(@$"{outputPath}");

                cert.FilePath = Path.Combine("cert", $@"certif-{um.ID}.pdf");
                _db.CertificateTBLs.Update(cert);
                _db.SaveChanges();
                Statics.Log("GenerateCertificateUseCase", "Ta upload");

                scpUploader.UploadFile(outputPath);
                Statics.Log("GenerateCertificateUseCase", "oops");

                outputPort.Handle(new GenericResponse<GenerateCertificateResponse>(new GenerateCertificateResponse
                {
                    Message = "ok",
                    Status = 200,
                    Link = Path.Join(cert.FileURL, cert.FilePath)

                }));
            }
            catch (Exception e)
            {
                Statics.Log("GenerateCertificateUseCase", "exception " + e.Message + e.InnerException);
                outputPort.Handle(new GenericResponse<GenerateCertificateResponse>(new GenerateCertificateResponse
                {
                    Message = e.Message + e.InnerException,
                    Status = 400,
                }));
            }
        }



    }
    #endregion

    #region GetTrophies
    public class GetTrophiesUseCase : IGetTrophiesUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        public IWordService WordService { get; }
        private IWebHostEnvironment _env;
        private IScpUploader scpUploader { get; }

        public GetTrophiesUseCase(IDBContext repository,
            IConfiguration configuration, IWordService wordService,
            IWebHostEnvironment hosting,
            IScpUploader scpUploader

            )
        {
            _db = repository;
            _env = hosting;
            _commonMethods = new CommonMethods(configuration, repository, _env);
            WordService = wordService;
            this.scpUploader = scpUploader;
        }

        public async Task handleAsync(GetTrophiesRequest message,
            IOutPutPort<GenericResponse<GetTrophiesResponse>> outputPort)
        {
            try
            {


                DateTime today = DateTime.Today;
                int daysUntilSaturday = ((int)DayOfWeek.Saturday - (int)today.DayOfWeek + 7) % 7;
                DateTime thisWeekSaturday = today.AddDays(-daysUntilSaturday); // شنبه همین هفته


                outputPort.Handle(new GenericResponse<GetTrophiesResponse>(new GetTrophiesResponse
                {
                    Message = "ok",
                    Status = 200,
                    CountAllMeetings = _db.MeetingTBLs.Count(),
                    CountAllPartis = _db.UserTBLToMeetingTBLs.Count(),
                    CountWeekActiveTeacher = _db.MeetingTBLs.Where(e => e.DateInsert > thisWeekSaturday).GroupBy(e => e.IDTeacher).Count(),
                    CountWeekMeeting = _db.MeetingTBLs.Count(e => e.DateInsert > thisWeekSaturday),
                    SharedOBJ_ServerDetails = new SharedOBJ_ServerDetails
                    {
                        DatabaseRecords = 15,
                        DatabaseUsage = 500,
                        DiskUsage = 18000,
                        MemoryUsage = 12000
                    },
                    SharedOBJ_ViewDetails = new SharedOBJ_ViewDetails
                    {
                        All = 18000,
                        Unique = 1400,
                        Chrome = _db.UserTBLToMeetingTBLLogs.Count(e => e.OS.Contains("Chrome")),
                        FireFox = _db.UserTBLToMeetingTBLLogs.Count(e => e.OS.Contains("Firefox")),
                        IE = _db.UserTBLToMeetingTBLLogs.Count(e => e.OS.Contains("IE")),
                        Opera = _db.UserTBLToMeetingTBLLogs.Count(e => e.OS.Contains("Opera")),
                        OtherBrowser = _db.UserTBLToMeetingTBLLogs.Count(e => e.OS.Contains("a")),
                        Safari = _db.UserTBLToMeetingTBLLogs.Count(e => e.OS.Contains("safari")),
                        Today = _db.UserTBLToMeetingTBLs.Count(e => e.DateInsert > DateTime.Today),
                        Joint = 0,
                        AverageTimeSpent = TimeSpan.MinValue.TotalMilliseconds,
                        Desktop = _db.UserTBLToMeetingTBLLogs.Count(e => e.OS.Contains("Windows")),
                        Mobile = _db.UserTBLToMeetingTBLLogs.Count(e => e.OS.ToLower().Contains("android")),
                        Tablet = _db.UserTBLToMeetingTBLLogs.Count(e => e.OS.ToLower().Contains("ios")),
                    }
                }));
            }
            catch (Exception e)
            {
                outputPort.Handle(new GenericResponse<GetTrophiesResponse>(new GetTrophiesResponse
                {
                    Message = e.Message + e.InnerException,
                    Status = 400,

                }));
            }
        }



    }
    #endregion

    #region GetTheMembers
    public class GetTheMembersUseCase : IGetTheMembersUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings bbb { get; }
        public GetTheMembersUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bbb
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.bbb = bbb;
        }

        public async Task handleAsync(GetTheMembersRequest message,
            IOutPutPort<GenericResponse<GetTheMembersResponse>> outputPort)
        {
            var init = await _commonMethods.Initialize<GetTheMembersRequest>(message);
            var user = init.Item1;
            var meet = init.Item2;
            if (meet == null || user == null)
            {
                outputPort.Handle(new GenericResponse<GetTheMembersResponse>(new GetTheMembersResponse
                {
                    Message = "forbidden",
                    Status = 403,
                }));
                return;
            }

            if (!_db.UserTBLToMeetingTBLs.Any(e => e.UUID == user.UUID && e.MeetID == meet.MeetID) &&
               !user.VerifyUserPermissions("manage_admins"))
            {
                outputPort.Handle(new GenericResponse<GetTheMembersResponse>(new GetTheMembersResponse
                {
                    Message = "دسترسی ندارید",
                    Status = 400
                }));
                return;
            }

            var data = _db.UserTBLToMeetingTBLs.Where(e => e.MeetID == meet.MeetID).Include(e => e.UserTBL).Select(e => new MiniUserToMeetJSON
            {
                ID = e.UserTBL.ID,
                Fullname = e.UserTBL.GetName(),
                IsRegistered = !string.IsNullOrEmpty(e.UserTBL.Email) || !string.IsNullOrEmpty(e.UserTBL.NationalCode),
                IsVIPMember = e.IsMember,
                UserMeetID = e.ID,
                IsHozuri = e.Explain == "HOZURI",
                AttendanceType = e.Explain == "HOZURI" ? "hozuri" : "virtual",
                NationalCode = !string.IsNullOrEmpty(e.NationalCode) ? e.NationalCode : e.UserTBL.NationalCode
            }).ToList();


            outputPort.Handle(new GenericResponse<GetTheMembersResponse>(new GetTheMembersResponse
            {
                Message = "ended",
                Status = 200,
                Data = data

            }));

        }
    }
    #endregion

    #region EndTheMeeting From BBB
    public class EndTheMeetingUseCase : IEndTheMeetingUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings bbb { get; }
        public EndTheMeetingUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bbb
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.bbb = bbb;
        }

        public async Task handleAsync(EndTheMeetingRequest message,
            IOutPutPort<GenericResponse<EndTheMeetingResponse>> outputPort)
        {
            var init = await _commonMethods.Initialize<EndTheMeetingRequest>(message);
            var user = init.Item1;
            var meet = init.Item2;
            if (meet == null || user == null)
            {
                outputPort.Handle(new GenericResponse<EndTheMeetingResponse>(new EndTheMeetingResponse
                {
                    Message = "forbidden",
                    Status = 403,
                }));
                return;
            }

            if (!_db.UserTBLToMeetingTBLs.Any(e => e.UUID == user.UUID && e.MeetID == meet.MeetID) &&
               !user.VerifyUserPermissions("manage_admins"))
            {
                outputPort.Handle(new GenericResponse<EndTheMeetingResponse>(new EndTheMeetingResponse
                {
                    Message = "دسترسی ندارید",
                    Status = 400
                }));
                return;
            }
            meet.SendToNajm = message.SendToNajm;
            meet.Status = MainEntity_Status.MEETING_END;
            meet.EndDate = DateTime.UtcNow;

            bool ended = await bbb.EndMeetingAsync(meet.MeetID.Split("-")[0], "mp");
            if (ended)
            {
                _db.Update(meet);
                _db.SaveChanges();
            }

            if (message.SendToNajm)
            {

                //var najmStatusCode = await _commonMethods.SyncWithNajm(meet.MeetID);

                //Statics.Log("EndTheMeeting", $"Najm sync executed with status code: {najmStatusCode}");
            }


            outputPort.Handle(new GenericResponse<EndTheMeetingResponse>(new EndTheMeetingResponse
            {
                Message = "ended",
                Status = 200,
            }));

        }
    }
    #endregion

    #region EndTheMeetingWithAPI
    public class EndTheMeetingWithAPIUseCase : IEndTheMeetingWithAPIUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings bbb { get; }
        public EndTheMeetingWithAPIUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bbb
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.bbb = bbb;
        }

        public async Task handleAsync(EndTheMeetingWithAPIRequest message,
            IOutPutPort<GenericResponse<EndTheMeetingWithAPIResponse>> outputPort)
        {
            long idUser = message.GeneralHeaders.UserTBL.ID;
            if (!message.GeneralHeaders.UserTBL.VerifyUserPermissions("create_meeting"))
            {
                outputPort.Handle(new GenericResponse<EndTheMeetingWithAPIResponse>(new EndTheMeetingWithAPIResponse
                {
                    Message = "دسترسی ندارید",
                    Status = 400
                }));
                return;
            }
            if (!_db.RoomTBLs.Any(e => e.IDOwnerTBL == message.GeneralHeaders.UserTBL.ID && e.FriendlyID == message.FriendlyID || (e.RoomTBLToUserTBLs.Any(r => r.ParticipatorTBL.ID == idUser))))
            {
                outputPort.Handle(new GenericResponse<EndTheMeetingWithAPIResponse>(new EndTheMeetingWithAPIResponse
                {
                    Message = "دسترسی ندارید",
                    Status = 400
                }));
                return;
            }
            var meet = await _db.MeetingTBLs.FirstOrDefaultAsync(e => e.RoomFriendlyID == message.FriendlyID &&
            !e.EndDate.HasValue);

            if (meet == null)
            {
                outputPort.Handle(new GenericResponse<EndTheMeetingWithAPIResponse>(new EndTheMeetingWithAPIResponse
                {
                    Message = "forbidden",
                    Status = 403,
                }));
                return;
            }
            meet.Status = MainEntity_Status.MEETING_END_BY_HANDY;
            meet.EndDate = DateTime.UtcNow;
            if (message.Type == -99) meet.Type = (MainEntity_Types)(-99);

            bool ended = await bbb.EndMeetingAsync(meet.MeetID.Split("-")[0], "mp");
            if (ended)
            {
                _db.Update(meet);
                _db.SaveChanges();
            }
            outputPort.Handle(new GenericResponse<EndTheMeetingWithAPIResponse>(new EndTheMeetingWithAPIResponse
            {
                Message = "ended",
                Status = 200,
            }));

        }
    }
    #endregion

    #region NewQuestion
    public class NewQuestionUseCase : INewQuestionUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings bbb { get; }
        public NewQuestionUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bbb
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.bbb = bbb;
        }

        public async Task handleAsync(NewQuestionRequest message,
            IOutPutPort<GenericResponse<NewQuestionResponse>> outputPort)
        {
            try
            {
                var init = await _commonMethods.Initialize<NewQuestionRequest>(message);
                var user = init.Item1;
                var meet = init.Item2;
                if (meet == null || user == null)
                {
                    outputPort.Handle(new GenericResponse<NewQuestionResponse>(new NewQuestionResponse
                    {
                        Message = "forbidden",
                        Status = 403,
                    }));
                    return;
                }
                var usermeet = _db.UserTBLToMeetingTBLs.Where(e => e.UUID == user.UUID && e.MeetID == meet.MeetID).First();
                _db.MeetQuestionTBLs.Add(new MeetQuestionTBL
                {
                    Question = message.Content,
                    Answer = "",
                    AnswerAgent = "",
                    IDUserTBLToMeeting = usermeet.ID,
                    MeetID = meet.MeetID,
                });
                _db.SaveChanges();

                outputPort.Handle(new GenericResponse<NewQuestionResponse>(new NewQuestionResponse
                {
                    Message = "ended",
                    Status = 200,
                }));

            }
            catch (Exception e)
            {
                Statics.Log("NewQuestionUseCase", e.Message);
            }

        }
    }
    #endregion

    #region GetQuestionOfMeet
    public class GetQuestionOfMeetUseCase : IGetQuestionOfMeetUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings bbb { get; }
        public GetQuestionOfMeetUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bbb
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.bbb = bbb;
        }

        public async Task handleAsync(GetQuestionOfMeetRequest message,
            IOutPutPort<GenericResponse<GetQuestionOfMeetResponse>> outputPort)
        {
            var init = await _commonMethods.Initialize<GetQuestionOfMeetRequest>(message);
            var user = init.Item1;
            var meet = init.Item2;
            if (meet == null || user == null)
            {
                outputPort.Handle(new GenericResponse<GetQuestionOfMeetResponse>(new GetQuestionOfMeetResponse
                {
                    Message = "forbidden",
                    Status = 403,
                }));
                return;
            }

            outputPort.Handle(new GenericResponse<GetQuestionOfMeetResponse>(new GetQuestionOfMeetResponse
            {
                Message = "ended",
                Status = 200,
                Questions = _db.MeetQuestionTBLs.Where(e => e.UserTBLToMeeting.UUID == user.UUID && e.UserTBLToMeeting.MeetID == meet.MeetID)
                .Include(e => e.UserTBLToMeeting).Select(e => new SharedOBJ_Question
                {
                    ID = e.ID,
                    NickName = e.UserTBLToMeeting.UserNickName,
                    Answered = e.Status == MainEntity_Status.QUESTION_ANSWERED,
                    Question = e.Question
                }).ToList(),
            }));

        }
    }
    #endregion

    #region QuestionAnswered
    public class QuestionAnsweredUseCase : IQuestionAnsweredUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings bbb { get; }
        public QuestionAnsweredUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bbb
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.bbb = bbb;
        }

        public async Task handleAsync(QuestionAnsweredRequest message,
            IOutPutPort<GenericResponse<QuestionAnsweredResponse>> outputPort)
        {
            var init = await _commonMethods.Initialize<QuestionAnsweredRequest>(message);
            var user = init.Item1;
            var meet = init.Item2;
            if (meet == null || user == null)
            {
                outputPort.Handle(new GenericResponse<QuestionAnsweredResponse>(new QuestionAnsweredResponse
                {
                    Message = "forbidden",
                    Status = 403,
                }));
                return;
            }
            if (!UserTBL.TYPE_ALLOWED_QUESTION_ACTION.Contains(user.Type))
            {
                outputPort.Handle(new GenericResponse<QuestionAnsweredResponse>(new QuestionAnsweredResponse
                {
                    Message = "ok",
                    Status = 202,
                }));
                return;
            }
            if (_db.MeetQuestionTBLs.Any(e => e.ID == message.ID))
            {
                var q = await _db.MeetQuestionTBLs.FindAsync(message.ID);
                q.Status = MainEntity_Status.QUESTION_ANSWERED;
                _db.Update(q);
                _db.SaveChanges();
            }
            outputPort.Handle(new GenericResponse<QuestionAnsweredResponse>(new QuestionAnsweredResponse
            {
                Message = "ended",
                Status = 200,
            }));

        }
    }
    #endregion

    #region GetSlideShow
    public class GetSlideShowUseCase : IGetSlideShowUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        public GetSlideShowUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
        }


        public async Task handleAsync(GetSlideShowRequest message,
            IOutPutPort<GenericResponse<GetSlideShowResponse>> outputPort)
        {
            if (_db.SlideshowTBL.Any(e => e.DateExpire != null && e.DateExpire < DateTime.UtcNow && e.Status == MainEntity_Status.Enabled))
            {
                var r = _db.SlideshowTBL.Where(e => e.DateExpire < DateTime.UtcNow && e.Status == MainEntity_Status.Enabled).ToList();
                foreach (var q in r)
                {
                    q.Status = MainEntity_Status.Disable;
                    _db.Update(q);
                }
                _db.SaveChanges();
            }
            if (!_db.SlideshowTBL.Any(e => e.Status == MainEntity_Status.Enabled))
            {
                outputPort.Handle(new GenericResponse<GetSlideShowResponse>(new GetSlideShowResponse
                {
                    Message = "empty",
                    Status = 404,
                    Data = new List<MiniSlideShowJSON>() { new MiniSlideShowJSON
                    {
                        Title="اقتصاد مقاومتی",
                        Href="https://hekmateislami.com/21348",
                        Type="image",

                        Link = "https://hekmateislami.com/wp-content/uploads/2026/03/%D8%B4%D8%B9%D8%A7%D8%B1-%D8%B3%D8%A7%D9%84-1405.webp",
                        ID=-1
                    } }
                }));
                return;
            }
            List<MiniSlideShowJSON> li = [];
            if (message.Page == "admin" && message.GeneralHeaders?.UserTBL?.VerifyUserPermissions("manage_users") == true)
            {
                li = _db.SlideshowTBL.OrderByDescending(e => e.ID).Select(e => new MiniSlideShowJSON
                {
                    Href = e.Href,
                    ID = e.ID,
                    Link = Statics.CombinePath(Statics.URLFiles, e.Path),
                    Type = string.IsNullOrEmpty(e.Explain) ? "image" : e.Explain,
                    Position = e.Status == MainEntity_Status.Enabled ? e.Position : 0,
                    Title = e.Name
                }).ToList();
            }
            else
            {
                li = _db.SlideshowTBL.Where(e => e.Status == MainEntity_Status.Enabled).OrderBy(e => e.Position).Select(e => new MiniSlideShowJSON
                {
                    Href = e.Href,
                    ID = e.ID,
                    Link = Statics.CombinePath(Statics.URLFiles, e.Path),
                    Position = e.Status == MainEntity_Status.Enabled ? e.Position : 0,
                    Type = string.IsNullOrEmpty(e.Explain) ? "image" : e.Explain,
                    Title = e.Name
                }).ToList();
            }


            outputPort.Handle(new GenericResponse<GetSlideShowResponse>(new GetSlideShowResponse
            {
                Message = "ok",
                Status = 200,
                Data = li
            }));

        }
    }
    #endregion

    #region EditSlideShow
    public class EditSlideShowUseCase : IEditSlideShowUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        public EditSlideShowUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
        }


        public async Task handleAsync(EditSlideShowRequest message,
            IOutPutPort<GenericResponse<EditSlideShowResponse>> outputPort)
        {
            List<MiniSlideShowJSON> li = [];
            if (message.GeneralHeaders?.UserTBL?.VerifyUserPermissions("manage_users") == true)
            {
                if (!_db.SlideshowTBL.Any(e => e.ID == message.IDSlideshow))
                {
                    outputPort.Handle(new GenericResponse<EditSlideShowResponse>(new EditSlideShowResponse
                    {
                        Message = "empty",
                        Status = 404,
                        Data = new List<MiniSlideShowJSON>() { new MiniSlideShowJSON
                    {
                        Title="اقتصاد مقاومتی",
                        Href="https://hekmateislami.com/21348",
                        Type="image",
                        Link = "https://hekmateislami.com/wp-content/uploads/2026/03/%D8%B4%D8%B9%D8%A7%D8%B1-%D8%B3%D8%A7%D9%84-1405.webp",
                        ID=-1
                    } }
                    }));
                    return;
                }
                var l = _db.SlideshowTBL.Find(message.IDSlideshow);
                if (message.Position <= 0)
                    l.Status = MainEntity_Status.Disable;
                else
                {
                    l.Status = MainEntity_Status.Enabled;
                    l.Position = message.Position;
                    if (!string.IsNullOrEmpty(message.Href))
                    {
                        l.Href = message.Href;
                    }
                }
                _db.Update(l);
                _db.SaveChanges();

                outputPort.Handle(new GenericResponse<EditSlideShowResponse>(new EditSlideShowResponse
                {
                    Message = "ok",
                    Status = 200,
                }));
                return;
            }



            outputPort.Handle(new GenericResponse<EditSlideShowResponse>(new EditSlideShowResponse
            {
                Message = "not found",
                Status = 400,
            }));

        }
    }
    #endregion

    #region InsertSlideShow
    public class InsertSlideShowUseCase : IInsertSlideShowUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        public InsertSlideShowUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
        }


        public async Task handleAsync(InsertSlideShowRequest message,
     IOutPutPort<GenericResponse<InsertSlideShowResponse>> outputPort)
        {
            try
            {
                // بررسی دسترسی ادمین
                if (message.GeneralHeaders?.UserTBL?.VerifyUserPermissions("manage_users") != true)
                {
                    outputPort.Handle(new GenericResponse<InsertSlideShowResponse>(new InsertSlideShowResponse
                    {
                        Message = "شما دسترسی لازم را ندارید",
                        Status = 403,
                    }));
                    return;
                }

                // بررسی وجود فایل
                if (message.File == null || message.File.Length == 0)
                {
                    outputPort.Handle(new GenericResponse<InsertSlideShowResponse>(new InsertSlideShowResponse
                    {
                        Message = "فایل اسلایدشو را انتخاب کنید",
                        Status = 400,
                    }));
                    return;
                }

                // بررسی پسوند فایل
                var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp" };
                var fileExtension = Path.GetExtension(message.File.FileName).ToLower();

                if (!allowedExtensions.Contains(fileExtension))
                {
                    outputPort.Handle(new GenericResponse<InsertSlideShowResponse>(new InsertSlideShowResponse
                    {
                        Message = "فرمت فایل مجاز نیست. فقط تصاویر (jpg, jpeg, png, gif, webp) قابل قبول هستند",
                        Status = 400,
                    }));
                    return;
                }

                // ایجاد نام یکتا برای فایل
                var uniqueFileName = $"{Guid.NewGuid()}{fileExtension}";

                // مسیر ذخیره فایل
                var uploadPath = @"C:\hekmatFiles\img\slider";

                // ایجاد پوشه اگر وجود ندارد
                if (!Directory.Exists(uploadPath))
                {
                    Directory.CreateDirectory(uploadPath);
                }

                var filePath = Path.Combine(uploadPath, uniqueFileName);

                // ذخیره فایل
                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    await message.File.CopyToAsync(stream);
                }

                // ایجاد لینک فایل
                var fileLink = $"/img/slider/{uniqueFileName}";

                // ایجاد اسلایدشوی جدید
                var slideShow = new SlideshowTBL
                {
                    Name = message.Title ?? "",
                    Href = message.Href ?? "",
                    Path = fileLink,
                    Position = message.Position > 0 ? message.Position : 0,
                    Status = message.Position > 0 ? MainEntity_Status.Enabled : MainEntity_Status.Disable,
                    DateInsert = DateTime.Now,
                    Type = MainEntity_Types.Normal,
                    Explain = "image",
                };

                // ذخیره در دیتابیس
                await _db.SlideshowTBL.AddAsync(slideShow);
                await _db.SaveChangesAsync();

                // پاسخ موفقیت‌آمیز
                outputPort.Handle(new GenericResponse<InsertSlideShowResponse>(new InsertSlideShowResponse
                {
                    Message = "اسلایدشو با موفقیت اضافه شد",
                    Status = 200,
                }));
            }
            catch (Exception ex)
            {
                // خطای سیستمی
                outputPort.Handle(new GenericResponse<InsertSlideShowResponse>(new InsertSlideShowResponse
                {
                    Message = $"خطا در ذخیره اسلایدشو: {ex.Message}",
                    Status = 500,
                }));
            }
        }
    }
    #endregion

    #region Contactus
    public class ContactusUseCase : IContactusUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        public ContactusUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
        }


        public async Task handleAsync(ContactusRequest message,
            IOutPutPort<GenericResponse<ContactusResponse>> outputPort)
        {
            if (_db.ContactUsTBL.Count(e => e.Explain == message.GeneralHeaders.RequestedIP && e.DateInsert > DateTime.Now.AddDays(-1)) > 5)
            {
                outputPort.Handle(new GenericResponse<ContactusResponse>(new ContactusResponse
                {
                    Message = "به دلیل تکرار بیش از حد، لطفا 24 ساعت بعد مجدد تلاش کنید یا با شماره زیر تماس بگیرید.",
                    Status = 400,
                }));
                return;
            }
            _db.ContactUsTBL.Add(new ContactUsTBL
            {
                Email = message.Email,
                Name = message.Name,
                Phone = message.Phone,
                Status = MainEntity_Status.CONTACTUS_SUBMITED,
                Text = message.Text,
                Type = MainEntity_Types.CONTACTUS_WEBSITE,
                Explain = message.GeneralHeaders.RequestedIP
            });
            _db.SaveChanges();
            outputPort.Handle(new GenericResponse<ContactusResponse>(new ContactusResponse
            {
                Message = "ok",
                Status = 200,
            }));

        }
    }
    #endregion

    #region SendOTPConfirmation
    public class SendOTPConfirmationUseCase : ISendOTPConfirmationUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        private ISendSMS sms { get; }
        public SendOTPConfirmationUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader,
            ISendSMS sms
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
            this.sms = sms;
        }




        public async Task handleAsync(SendOTPConfirmationRequest message,
            IOutPutPort<GenericResponse<SendOTPConfirmationResponse>> outputPort)
        {
            UserTBL? user = null;
            string targetPhone = "";

            if (!string.IsNullOrWhiteSpace(message.NationalCode))
            {
                var nationalCode = message.NationalCode.Trim();
                user = await _db.UserTBLs.FirstOrDefaultAsync(e => e.NationalCode == nationalCode && e.IsMemberVIP);
                if (user == null)
                {
                    var userExists = await _db.UserTBLs.AnyAsync(e => e.NationalCode == nationalCode);
                    if (userExists)
                    {
                        outputPort.Handle(new GenericResponse<SendOTPConfirmationResponse>(new SendOTPConfirmationResponse
                        {
                            Message = "شما به عنوان عضو مجمع ثبت نشده‌اید. لطفاً با دبیرخانه تماس بگیرید",
                            Status = 403,
                        }));
                        return;
                    }
                    outputPort.Handle(new GenericResponse<SendOTPConfirmationResponse>(new SendOTPConfirmationResponse
                    {
                        Message = "کد ملی وارد شده در لیست اعضای مجمع یافت نشد",
                        Status = 404,
                    }));
                    return;
                }

                if (string.IsNullOrWhiteSpace(user.PhoneNumber))
                {
                    outputPort.Handle(new GenericResponse<SendOTPConfirmationResponse>(new SendOTPConfirmationResponse
                    {
                        Message = "کد ملی شما ثبت شده است ولی شماره ای ندارید.",
                        Status = 400,
                    }));
                    return;
                }
                targetPhone = user.PhoneNumber;
            }
            else if (!string.IsNullOrWhiteSpace(message.Phone))
            {
                targetPhone = message.Phone;
            }
            else
            {
                outputPort.Handle(new GenericResponse<SendOTPConfirmationResponse>(new SendOTPConfirmationResponse
                {
                    Message = "لطفاً کد ملی خود را وارد نمایید",
                    Status = 400,
                }));
                return;
            }

            var validator = PhoneValidator.Verify(targetPhone);
            if (!validator.IsValid)
            {
                outputPort.Handle(new GenericResponse<SendOTPConfirmationResponse>(new SendOTPConfirmationResponse
                {
                    Message = "شماره همراه ثبت شده نامعتبر است",
                    Status = 400,
                }));
                return;
            }

            if (user == null)
            {
                user = await _db.UserTBLs.FirstOrDefaultAsync(e => e.PhoneNumber == validator.NormalizedPhoneNumber && e.IsMemberVIP);
                if (user == null)
                {
                    outputPort.Handle(new GenericResponse<SendOTPConfirmationResponse>(new SendOTPConfirmationResponse
                    {
                        Message = "شماره یا کاربر عضو مجمع یافت نشد",
                        Status = 404,
                    }));
                    return;
                }
            }

            if (_db.UserTBLLogs.Count(e => e.Key == UserTBLLogs.KEY_SMS && e.IDUser == user.ID && e.DateInsert.AddHours(+5) > DateTime.UtcNow) > 5)
            {
                outputPort.Handle(new GenericResponse<SendOTPConfirmationResponse>(new SendOTPConfirmationResponse
                {
                    Message = "تعداد درخواست پیامک بیش از حد مجاز بود. لطفاً کمی بعد تلاش کنید",
                    Status = 403,
                }));
                return;
            }

            int code = new Random().Next(1000, 9999);
            byte[] otph, otps;
            _commonMethods.CreatePasswordHash(code.ToString(), out otph, out otps);
            user.OTPHash = otph;
            user.OTPSalt = otps;
            user.AddIP(message.GeneralHeaders.RequestedIP);
            var g = Guid.NewGuid();
            while (_db.UserTBLs.Any(r => r.AllowedGUID.Any(e => e == g)))
            {
                g = Guid.NewGuid();
            }
            user.AddGuid(g);
            _db.Update(user);
            _db.UserTBLLogs.Add(new UserTBLLogs
            {
                Key = UserTBLLogs.KEY_SMS,
                Value = "",
                IDUser = user.ID,
                DateInsert = DateTime.UtcNow,
            });
            string guid = Guid.NewGuid().ToString();
            _db.UserTBLLogs.Add(new UserTBLLogs
            {
                Key = UserTBLLogs.KEY_CODE,
                Value = guid.ToString(),
                IDUser = user.ID,
                Explain = code.ToString(),
                DateInsert = DateTime.UtcNow,
            });
            user.OTPExpire = DateTime.UtcNow.AddHours(1);
            _db.SaveChanges();

            await sms.SendOTP(validator.NormalizedPhoneNumber, code);

            string rawNumber = validator.NormalizedPhoneNumber;
            string maskedNumber = "";
            if (rawNumber.Length >= 10)
            {
                if (rawNumber.StartsWith("0"))
                {
                    maskedNumber = rawNumber.Substring(0, 4) + "*****" + rawNumber.Substring(rawNumber.Length - 2);
                }
                else
                {
                    maskedNumber = "0" + rawNumber.Substring(0, 3) + "*****" + rawNumber.Substring(rawNumber.Length - 2);
                }
            }
            else
            {
                maskedNumber = rawNumber;
            }

            outputPort.Handle(new GenericResponse<SendOTPConfirmationResponse>(new SendOTPConfirmationResponse
            {
                Message = "ok",
                Guid = guid,
                MaskedPhone = maskedNumber,
                Phone = maskedNumber,
                Status = 200,
            }));

        }
    }
    #endregion

    #region ConfirmOTP
    public class ConfirmOTPUseCase : IConfirmOTPUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        private ISendSMS sms { get; }
        public ConfirmOTPUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader,
            ISendSMS sms
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
            this.sms = sms;
        }




        public async Task handleAsync(ConfirmOTPRequest message,
            IOutPutPort<GenericResponse<ConfirmOTPResponse>> outputPort)
        {
            var userLog = await _db.UserTBLLogs.Where(e => e.Value == message.Guid).Include(e => e.User).OrderByDescending(e => e.ID).FirstOrDefaultAsync();
            if (userLog == null)
            {
                outputPort.Handle(new GenericResponse<ConfirmOTPResponse>(new ConfirmOTPResponse
                {
                    Message = "کد شما یا منقضی شده یا وجود ندارد دوباره تلاش کنید",
                    Status = 400,
                })); return;
            }
            var validator = PhoneValidator.Verify(userLog.User.PhoneNumber);
            if (!validator.IsValid)
            {
                outputPort.Handle(new GenericResponse<ConfirmOTPResponse>(new ConfirmOTPResponse
                {
                    Message = "شماره اشتباهه",
                    Status = 400,
                })); return;
            }
            if (!_db.UserTBLs.Any(e => e.PhoneNumber == validator.NormalizedPhoneNumber && e.IsMemberVIP))
            {
                outputPort.Handle(new GenericResponse<ConfirmOTPResponse>(new ConfirmOTPResponse
                {
                    Message = "شماره یافت نشد",
                    Status = 404,
                })); return;
            }
            var user = userLog.User;

            if (!user.OTPExpire.HasValue || user.OTPExpire.Value < DateTime.UtcNow)
            {
                outputPort.Handle(new GenericResponse<ConfirmOTPResponse>(new ConfirmOTPResponse
                {
                    Message = "کد شما منقضی شده است",
                    Status = 403,
                }));
                return;
            }

            string token = "";
            var verify = _commonMethods.VerifyPasswordHash(message.Code, user.OTPHash, user.OTPSalt);
            if (verify)
            {
                token = Statics.GenerateJWTLoginVC2(user, message.GeneralHeaders);
                user.OTPSalt = Array.Empty<byte>();
                user.OTPHash = Array.Empty<byte>();
                user.OTPExpire = DateTime.MinValue;
                _db.Update(user);
                _db.SaveChanges();
            }

            string rawNumber = validator.NormalizedPhoneNumber;
            string maskedNumber = rawNumber.Length >= 10
                ? (rawNumber.StartsWith("0") ? rawNumber.Substring(0, 4) + "*****" + rawNumber.Substring(rawNumber.Length - 2) : "0" + rawNumber.Substring(0, 3) + "*****" + rawNumber.Substring(rawNumber.Length - 2))
                : rawNumber;

            outputPort.Handle(new GenericResponse<ConfirmOTPResponse>(new ConfirmOTPResponse
            {
                Message = verify ? "ok" : "کد وارد شده نادرست میباشد!",
                Status = verify ? 200 : 403,
                Token = token,
                Fullname = verify ? user.GetName() : null,
                NationalCode = verify ? user.NationalCode : null,
                MaskedPhone = maskedNumber,
                Phone = verify ? user.PhoneNumber : null
            }));

        }
    }
    #endregion

    #region SendOTPRoomSubscribedUser
    public class SendOTPRoomSubscribedUserUseCase : ISendOTPRoomSubscribedUserUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private ISendSMS sms { get; }
        
        public SendOTPRoomSubscribedUserUseCase(IDBContext repository,
            IConfiguration configuration,
            ISendSMS sms)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.sms = sms;
        }

        public async Task handleAsync(SendOTPRoomSubscribedUserRequest message,
            IOutPutPort<GenericResponse<SendOTPRoomSubscribedUserResponse>> outputPort)
        {
            if (string.IsNullOrWhiteSpace(message.NationalCode))
            {
                outputPort.Handle(new GenericResponse<SendOTPRoomSubscribedUserResponse>(new SendOTPRoomSubscribedUserResponse
                {
                    Message = "لطفاً کد ملی خود را وارد نمایید",
                    Status = 400,
                }));
                return;
            }

            var nationalCode = message.NationalCode.Trim();
            var user = await _db.UserTBLs.FirstOrDefaultAsync(e => e.NationalCode == nationalCode);
            if (user == null)
            {
                outputPort.Handle(new GenericResponse<SendOTPRoomSubscribedUserResponse>(new SendOTPRoomSubscribedUserResponse
                {
                    Message = "کد ملی وارد شده در سیستم یافت نشد. لطفاً در سامانه ثبت نام کنید.",
                    Status = 404,
                }));
                return;
            }

            if (string.IsNullOrWhiteSpace(user.PhoneNumber))
            {
                outputPort.Handle(new GenericResponse<SendOTPRoomSubscribedUserResponse>(new SendOTPRoomSubscribedUserResponse
                {
                    Message = "شماره موبایلی برای این حساب کاربری ثبت نشده است.",
                    Status = 400,
                }));
                return;
            }

            var validator = PhoneValidator.Verify(user.PhoneNumber);
            if (!validator.IsValid)
            {
                outputPort.Handle(new GenericResponse<SendOTPRoomSubscribedUserResponse>(new SendOTPRoomSubscribedUserResponse
                {
                    Message = "شماره همراه ثبت شده نامعتبر است",
                    Status = 400,
                }));
                return;
            }

            if (_db.UserTBLLogs.Count(e => e.Key == UserTBLLogs.KEY_SMS && e.IDUser == user.ID && e.DateInsert.AddHours(5) > DateTime.UtcNow) > 5)
            {
                outputPort.Handle(new GenericResponse<SendOTPRoomSubscribedUserResponse>(new SendOTPRoomSubscribedUserResponse
                {
                    Message = "تعداد درخواست پیامک بیش از حد مجاز بود. لطفاً کمی بعد تلاش کنید",
                    Status = 403,
                }));
                return;
            }

            int code = new Random().Next(1000, 9999);
            byte[] otph, otps;
            _commonMethods.CreatePasswordHash(code.ToString(), out otph, out otps);
            user.OTPHash = otph;
            user.OTPSalt = otps;
            user.Explain = code.ToString();
            user.AddIP(message.GeneralHeaders.RequestedIP);
            
            var g = Guid.NewGuid();
            while (_db.UserTBLs.Any(r => r.AllowedGUID.Any(e => e == g)))
            {
                g = Guid.NewGuid();
            }
            user.AddGuid(g);
            _db.Update(user);
            
            _db.UserTBLLogs.Add(new UserTBLLogs
            {
                Key = UserTBLLogs.KEY_SMS,
                Value = "",
                IDUser = user.ID,
                DateInsert = DateTime.UtcNow,
            });
            
            string guid = Guid.NewGuid().ToString();
            _db.UserTBLLogs.Add(new UserTBLLogs
            {
                Key = UserTBLLogs.KEY_CODE,
                Value = guid.ToString(),
                IDUser = user.ID,
                Explain = code.ToString(),
                DateInsert = DateTime.UtcNow,
            });
            
            user.OTPExpire = DateTime.UtcNow.AddHours(1);
            _db.SaveChanges();

            await sms.SendOTP(validator.NormalizedPhoneNumber, code);

            string rawNumber = validator.NormalizedPhoneNumber;
            string maskedNumber = rawNumber.Length >= 10
                ? (rawNumber.StartsWith("0") ? rawNumber.Substring(0, 4) + "*****" + rawNumber.Substring(rawNumber.Length - 2) : "0" + rawNumber.Substring(0, 3) + "*****" + rawNumber.Substring(rawNumber.Length - 2))
                : rawNumber;

            outputPort.Handle(new GenericResponse<SendOTPRoomSubscribedUserResponse>(new SendOTPRoomSubscribedUserResponse
            {
                Message = "ok",
                Guid = guid,
                MaskedPhone = maskedNumber,
                Phone = maskedNumber,
                Status = 200,
            }));
        }
    }
    #endregion

    #region ConfirmOTPRoomSubscribedUser
    public class ConfirmOTPRoomSubscribedUserUseCase : IConfirmOTPRoomSubscribedUserUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        
        public ConfirmOTPRoomSubscribedUserUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(ConfirmOTPRoomSubscribedUserRequest message,
            IOutPutPort<GenericResponse<ConfirmOTPRoomSubscribedUserResponse>> outputPort)
        {
            var userLog = await _db.UserTBLLogs.FirstOrDefaultAsync(e => e.Value == message.Guid && e.Key == UserTBLLogs.KEY_CODE);
            if (userLog == null)
            {
                outputPort.Handle(new GenericResponse<ConfirmOTPRoomSubscribedUserResponse>(new ConfirmOTPRoomSubscribedUserResponse
                {
                    Message = "کد وارد شده نادرست میباشد!",
                    Status = 403,
                }));
                return;
            }
            
            var user = await _db.UserTBLs.FirstOrDefaultAsync(e => e.ID == userLog.IDUser);
            if (user == null || user.OTPExpire < DateTime.UtcNow)
            {
                outputPort.Handle(new GenericResponse<ConfirmOTPRoomSubscribedUserResponse>(new ConfirmOTPRoomSubscribedUserResponse
                {
                    Message = "کد شما منقضی شده است",
                    Status = 403,
                }));
                return;
            }

            string token = "";
            var verify = _commonMethods.VerifyPasswordHash(message.Code, user.OTPHash, user.OTPSalt);
            if (verify)
            {
                token = Statics.GenerateJWTLoginVC2(user, message.GeneralHeaders);
                user.OTPSalt = Array.Empty<byte>();
                user.OTPHash = Array.Empty<byte>();
                user.OTPExpire = DateTime.MinValue;
                user.Explain = null;
                _db.Update(user);
                _db.SaveChanges();
            }

            var validator = PhoneValidator.Verify(user.PhoneNumber);
            string rawNumber = validator.NormalizedPhoneNumber;
            string maskedNumber = rawNumber.Length >= 10
                ? (rawNumber.StartsWith("0") ? rawNumber.Substring(0, 4) + "*****" + rawNumber.Substring(rawNumber.Length - 2) : "0" + rawNumber.Substring(0, 3) + "*****" + rawNumber.Substring(rawNumber.Length - 2))
                : rawNumber;

            outputPort.Handle(new GenericResponse<ConfirmOTPRoomSubscribedUserResponse>(new ConfirmOTPRoomSubscribedUserResponse
            {
                Message = verify ? "ok" : "کد وارد شده نادرست میباشد!",
                Status = verify ? 200 : 403,
                Token = token,
                Fullname = verify ? user.GetName() : null,
                NationalCode = verify ? user.NationalCode : null,
                MaskedPhone = maskedNumber,
                Phone = verify ? user.PhoneNumber : null
            }));
        }
    }
    #endregion

    #region VerifyCertificateUser
    public class VerifyCertificateUserUseCase : IVerifyCertificateUserUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private ISendSMS sms { get; }

        public VerifyCertificateUserUseCase(IDBContext repository,
            IConfiguration configuration,
            ISendSMS sms)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.sms = sms;
        }

        public async Task handleAsync(VerifyCertificateUserRequest message,
            IOutPutPort<GenericResponse<VerifyCertificateUserResponse>> outputPort)
        {
            string cleanPhone = message.Phone?.Trim() ?? "";
            string cleanNatCode = message.NationalCode?.Trim() ?? "";

            if (string.IsNullOrWhiteSpace(cleanPhone) && string.IsNullOrWhiteSpace(cleanNatCode))
            {
                outputPort.Handle(new GenericResponse<VerifyCertificateUserResponse>(new VerifyCertificateUserResponse
                {
                    Message = "لطفاً شماره همراه یا کد ملی خود را وارد نمایید",
                    Status = 400,
                }));
                return;
            }

            string normPhone = "";
            string localPhone = "";
            if (!string.IsNullOrWhiteSpace(cleanPhone))
            {
                var validator = PhoneValidator.Verify(cleanPhone);
                if (!validator.IsValid)
                {
                    outputPort.Handle(new GenericResponse<VerifyCertificateUserResponse>(new VerifyCertificateUserResponse
                    {
                        Message = "شماره همراه وارد شده نامعتبر است",
                        Status = 400,
                    }));
                    return;
                }
                normPhone = validator.NormalizedPhoneNumber;
                localPhone = normPhone.StartsWith("+98") ? "0" + normPhone.Substring(3) : normPhone;
            }

            UserTBL? user = null;
            // اگر شماره موبایل از قبل در سیستم بود با همان لاگین میکند (کد ملی در نظر گرفته نمیشود)
            if (!string.IsNullOrWhiteSpace(cleanPhone))
            {
                user = await _db.UserTBLs.FirstOrDefaultAsync(e =>
                    e.PhoneNumber == normPhone || e.PhoneNumber == localPhone || e.PhoneNumber == cleanPhone);
            }
            else if (!string.IsNullOrWhiteSpace(cleanNatCode))
            {
                user = await _db.UserTBLs.FirstOrDefaultAsync(e => e.NationalCode == cleanNatCode);
            }

            string? candidateUUID = !string.IsNullOrWhiteSpace(message.UUID) ? message.UUID.Trim() : message.GeneralHeaders?.BBBUserToken?.Trim();
            if (user == null && !string.IsNullOrWhiteSpace(candidateUUID) && candidateUUID.StartsWith("userVc2-Rand"))
            {
                user = await _db.UserTBLs.FirstOrDefaultAsync(e => e.UUID == candidateUUID);
            }

            if (user == null)
            {
                string finalUUID = (!string.IsNullOrWhiteSpace(candidateUUID) && candidateUUID.StartsWith("userVc2-Rand"))
                    ? candidateUUID
                    : "userVc2-Rand_" + Guid.NewGuid().ToString();

                user = new UserTBL
                {
                    UUID = finalUUID,
                    PhoneNumber = !string.IsNullOrWhiteSpace(localPhone) ? localPhone : cleanPhone,
                    NationalCode = cleanNatCode,
                    Firstname = !string.IsNullOrWhiteSpace(message.Name) ? message.Name.Trim() : "کاربر",
                    LastName = "",
                    Type = MainEntity_Types.USER_VIEWER,
                    Status = MainEntity_Status.USER_ACTIVE,
                    DateInsert = DateTime.UtcNow
                };
                user.AddGuid(Guid.NewGuid());
                _db.UserTBLs.Add(user);
                await _db.SaveChangesAsync();
            }

            string targetPhone = !string.IsNullOrWhiteSpace(normPhone) ? normPhone : (user.PhoneNumber ?? "");
            var targetValidator = PhoneValidator.Verify(targetPhone);
            if (!targetValidator.IsValid)
            {
                outputPort.Handle(new GenericResponse<VerifyCertificateUserResponse>(new VerifyCertificateUserResponse
                {
                    Message = "شماره همراه معتبری جهت ارسال پیامک تایید یافت نشد. لطفاً شماره همراه خود را وارد نمایید",
                    Status = 400,
                }));
                return;
            }
            string sendNormPhone = targetValidator.NormalizedPhoneNumber;

            if (_db.UserTBLLogs.Count(e => e.Key == UserTBLLogs.KEY_SMS && e.IDUser == user.ID && e.DateInsert.AddHours(+5) > DateTime.UtcNow) > 5)
            {
                outputPort.Handle(new GenericResponse<VerifyCertificateUserResponse>(new VerifyCertificateUserResponse
                {
                    Message = "تعداد درخواست پیامک بیش از حد مجاز بود. لطفاً کمی بعد تلاش کنید",
                    Status = 403,
                }));
                return;
            }

            int code = new Random().Next(1000, 9999);
            byte[] otph, otps;
            _commonMethods.CreatePasswordHash(code.ToString(), out otph, out otps);
            user.OTPHash = otph;
            user.OTPSalt = otps;
            user.OTPExpire = DateTime.UtcNow.AddMinutes(10);
            if (message.GeneralHeaders != null && !string.IsNullOrEmpty(message.GeneralHeaders.RequestedIP))
            {
                user.AddIP(message.GeneralHeaders.RequestedIP);
            }
            _db.Update(user);

            _db.UserTBLLogs.Add(new UserTBLLogs
            {
                Key = UserTBLLogs.KEY_SMS,
                Value = "",
                IDUser = user.ID,
                DateInsert = DateTime.UtcNow,
            });
            string guid = Guid.NewGuid().ToString();
            _db.UserTBLLogs.Add(new UserTBLLogs
            {
                Key = UserTBLLogs.KEY_CODE,
                Value = guid,
                IDUser = user.ID,
                Explain = code.ToString(),
                DateInsert = DateTime.UtcNow,
            });
            await _db.SaveChangesAsync();

            await sms.SendOTP(sendNormPhone, code);

            string rawNumber = sendNormPhone;
            string maskedNumber = rawNumber.Length >= 10
                ? (rawNumber.StartsWith("0") ? rawNumber.Substring(0, 4) + "*****" + rawNumber.Substring(rawNumber.Length - 2) : "0" + rawNumber.Substring(0, 3) + "*****" + rawNumber.Substring(rawNumber.Length - 2))
                : rawNumber;

            outputPort.Handle(new GenericResponse<VerifyCertificateUserResponse>(new VerifyCertificateUserResponse
            {
                Message = "ok",
                Status = 200,
                Guid = guid,
                MaskedPhone = maskedNumber,
                Phone = !string.IsNullOrWhiteSpace(localPhone) ? localPhone : user.PhoneNumber
            }));
        }
    }
    #endregion

    #region ConfirmCertVerification
    public class ConfirmCertVerificationUseCase : IConfirmCertVerificationUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;

        public ConfirmCertVerificationUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(ConfirmCertVerificationRequest message,
            IOutPutPort<GenericResponse<ConfirmCertVerificationResponse>> outputPort)
        {
            var userLog = await _db.UserTBLLogs.Where(e => e.Value == message.Guid).Include(e => e.User).OrderByDescending(e => e.ID).FirstOrDefaultAsync();
            if (userLog == null || userLog.User == null)
            {
                outputPort.Handle(new GenericResponse<ConfirmCertVerificationResponse>(new ConfirmCertVerificationResponse
                {
                    Message = "کد شما یا منقضی شده یا وجود ندارد، لطفاً دوباره تلاش کنید",
                    Status = 400,
                }));
                return;
            }

            var user = userLog.User;
            if (!user.OTPExpire.HasValue || user.OTPExpire.Value < DateTime.UtcNow)
            {
                outputPort.Handle(new GenericResponse<ConfirmCertVerificationResponse>(new ConfirmCertVerificationResponse
                {
                    Message = "کد شما منقضی شده است",
                    Status = 403,
                }));
                return;
            }

            var verify = _commonMethods.VerifyPasswordHash(message.Code, user.OTPHash, user.OTPSalt);
            if (!verify)
            {
                outputPort.Handle(new GenericResponse<ConfirmCertVerificationResponse>(new ConfirmCertVerificationResponse
                {
                    Message = "کد وارد شده نادرست می‌باشد!",
                    Status = 403,
                }));
                return;
            }

            if (!string.IsNullOrWhiteSpace(message.NationalCode))
            {
                user.NationalCode = message.NationalCode.Trim();
            }
            if (!string.IsNullOrWhiteSpace(message.Phone))
            {
                var v = PhoneValidator.Verify(message.Phone.Trim());
                string savePhone = v.IsValid
                    ? (v.NormalizedPhoneNumber.StartsWith("+98") ? "0" + v.NormalizedPhoneNumber.Substring(3) : v.NormalizedPhoneNumber)
                    : message.Phone.Trim();
                user.PhoneNumber = savePhone;
            }
            if (!string.IsNullOrWhiteSpace(message.Name) && (string.IsNullOrEmpty(user.Firstname) || user.Firstname == "کاربر"))
            {
                user.Firstname = message.Name.Trim();
            }

            user.OTPSalt = Array.Empty<byte>();
            user.OTPHash = Array.Empty<byte>();
            user.OTPExpire = DateTime.MinValue;
            if (string.IsNullOrEmpty(user.UUID))
            {
                user.UUID = "userVc2-Rand_" + Guid.NewGuid().ToString();
            }
            if (user.AllowedGUID == null || !user.AllowedGUID.Any())
            {
                user.AddGuid(Guid.NewGuid());
            }
            _db.Update(user);
            await _db.SaveChangesAsync();

            string token = Statics.GenerateJWTLoginVC2(user, message.GeneralHeaders);

            outputPort.Handle(new GenericResponse<ConfirmCertVerificationResponse>(new ConfirmCertVerificationResponse
            {
                Message = "ok",
                Status = 200,
                Token = token,
                Fullname = user.GetName(),
                NationalCode = user.NationalCode,
                Phone = user.PhoneNumber,
                IsMemberVIP = user.IsMemberVIP
            }));
        }
    }
    #endregion

    #region GetProfileInfo
    public class GetProfileInfoUseCase : IGetProfileInfoUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        public GetProfileInfoUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
        }


        public async Task handleAsync(GetProfileInfoRequest message,
            IOutPutPort<GenericResponse<GetProfileInfoResponse>> outputPort)
        {
            message.Username = message.Username.TrimStart('@');

            if (!_db.UserTBLs.Any(e => e.Username == message.Username))
            {
                outputPort.Handle(new GenericResponse<GetProfileInfoResponse>(new GetProfileInfoResponse
                {
                    Message = "Nouser",
                    Status = 404,

                }));
                return;
            }
            if (message.GeneralHeaders.UserTBL != null)
            {

                var li = _db.UserTBLs.Where(e => e.Username == message.Username)
                    .Include(e => e.Followers).Include(e => e.Followings).Select(e => new MiniProfileJSON
                    {
                        ID = e.ID,
                        Avatar = string.IsNullOrEmpty(e.AvatarPath) ? Statics.CombinePath(Statics.URLFiles, Statics.DEF_AVATAR_PATH) : Statics.CombinePath(Statics.URLFiles, e.AvatarPath),
                        Bio = e.GetRole(),
                        FollowersCount = e.Followers.Count,
                        IsFollowing = e.Followings.Any(r => r.IDFollower == message.GeneralHeaders.UserTBL.ID),
                        Name = e.Firstname

                    }).First();

                outputPort.Handle(new GenericResponse<GetProfileInfoResponse>(new GetProfileInfoResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = li
                }));
            }
            else
            {

                var li = _db.UserTBLs.Where(e => ((int)e.Status) >= 500)
                 .Include(e => e.Followers).Include(e => e.Followings).Select(e => new MiniProfileJSON
                 {
                     ID = e.ID,
                     Avatar = Statics.CombinePath(Statics.URLFiles, string.IsNullOrEmpty(e.AvatarPath) ? Statics.DEF_AVATAR_PATH : e.AvatarPath),
                     Bio = e.GetRole(),
                     FollowersCount = e.Followers.Count,
                     IsFollowing = false,
                     Name = string.IsNullOrEmpty(e.Firstname) ? "" : e.Firstname

                 }).First();

                outputPort.Handle(new GenericResponse<GetProfileInfoResponse>(new GetProfileInfoResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = li
                }));
            }

        }
    }
    #endregion

    #region FollowProfile
    public class FollowProfileUseCase : IFollowProfileUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings IBBBGetMeetings { get; }
        private IScpUploader IScpUploader { get; }
        public FollowProfileUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bBBGetMeetings,
            IScpUploader IScpUploader
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            IBBBGetMeetings = bBBGetMeetings;
            this.IScpUploader = IScpUploader;
        }


        public async Task handleAsync(FollowProfileRequest message,
            IOutPutPort<GenericResponse<FollowProfileResponse>> outputPort)
        {

            message.Username = message.Username.TrimStart('@');
            if (!_db.UserTBLs.Any(e => e.Username == message.Username))
            {
                outputPort.Handle(new GenericResponse<FollowProfileResponse>(new FollowProfileResponse
                {
                    Message = "Nouser",
                    Status = 404,

                }));
                return;
            }
            var user = _db.UserTBLs.Where(e => e.Username == message.Username).First();
            if (message.GeneralHeaders.UserTBL != null)
            {

                bool isFollowing = false;

                if (_db.UserTBLToUserTBLs.Any(e => e.IDFollower == message.GeneralHeaders.UserTBL.ID && e.Following.Username == message.Username))
                {
                    _db.Database.ExecuteSqlRaw(
                       "DELETE FROM Hekmat.UserTBLToUserTBL WHERE IDFollowing = {0} AND IDFollower = {1}",
                        user.ID, message.GeneralHeaders.UserTBL.ID);
                    isFollowing = false;
                }
                else
                {
                    _db.UserTBLToUserTBLs.Add(new UserTBLToUserTBL
                    {
                        IDFollower = message.GeneralHeaders.UserTBL.ID,
                        IDFollowing = user.ID,
                    });
                    _db.SaveChanges();
                    isFollowing = true;
                }


                outputPort.Handle(new GenericResponse<FollowProfileResponse>(new FollowProfileResponse
                {
                    Message = "ok",
                    Status = 200,
                    IsFollowing = isFollowing,
                    NewFollowersCount = _db.UserTBLToUserTBLs.Count(e => e.IDFollowing == user.ID)
                }));
            }
            else
            {


                outputPort.Handle(new GenericResponse<FollowProfileResponse>(new FollowProfileResponse
                {
                    Message = "Not allowed",
                    Status = 403,
                }));
            }

        }
    }
    #endregion

    #region GetHekmatShobe
    public class GetHekmatShobeUseCase : IGetHekmatShobeUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IMemoryCache _memoryCache;
        private readonly IConfiguration _configuration;

        public GetHekmatShobeUseCase(IDBContext repository,
            IConfiguration configuration,
            IMemoryCache memoryCache)
        {
            _db = repository;
            _configuration = configuration;
            _memoryCache = memoryCache;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(GetHekmatShobeRequest message,
            IOutPutPort<GenericResponse<GetHekmatShobeResponse>> outputPort)
        {
            try
            {


                //Statics.Log("GetHekmatShobeUseCase", JsonConvert.SerializeObject(message.GeneralHeaders));

                string cacheKey = "HekmatShobeList";

                // Try to get data from cache
                if (!_memoryCache.TryGetValue(cacheKey, out List<MiniShobeJSON> cachedData))
                {
                    // Data not in cache, retrieve from database
                    Statics.Log("GetHekmatShobeUseCase", "Cache miss - retrieving from database");

                    var users = await _db.UserTBLs
                      .Where(e => e.IsHekmatShobe)
                      .Select(e => new { e.ID, e.AvatarPath, e.Firstname, e.LastName })
                      .ToListAsync();
                    var userIds = users.Select(u => u.ID).ToList();
                    var rooms = await _db.RoomTBLs
                        .Where(r => r.Status != MainEntity_Status.Delete && userIds.Contains(r.IDOwnerTBL))
                        .Select(r => new
                        {
                            r.IDOwnerTBL,
                            r.Title,
                            r.FriendlyID,
                            r.IsSubscribed,
                            r.Avatar,
                            MeetingCount = r.MeetingTBLs.Count(),
                            ParticipantCount = r.MeetingTBLs.Sum(m => m.UserTBLToMeetingTBLs.Count)
                        })
                        .ToListAsync();


                    cachedData = users.Select(u => new MiniShobeJSON
                    {
                        Avatar = Statics.CombinePath(Statics.URLFiles, u.AvatarPath),
                        Fullname = $"{u.Firstname} {u.LastName}",
                        ID = u.ID,
                        Room = rooms.Where(r => r.IDOwnerTBL == u.ID)
                        .Select(r => new MiniRoomJSON
                        {
                            Title = r.Title,
                            RoomID = r.FriendlyID,
                            IsSubscribed = r.IsSubscribed,
                            Avatar = Statics.CombinePath(Statics.URLFiles, r.Avatar),
                            Count = r.MeetingCount, // یا محاسبه با شرط خاص
                            CountPartis = r.ParticipantCount
                        }).ToList()
                    }).ToList();


                    // Configure cache options
                    var cacheOptions = new MemoryCacheEntryOptions()
                        .SetSlidingExpiration(TimeSpan.FromMinutes(30))  // Reset expiration if accessed
                        .SetAbsoluteExpiration(TimeSpan.FromHours(2))     // Absolute expiration time
                        .SetPriority(CacheItemPriority.Normal)            // Cache priority
                        .SetSize(1);                                      // Size for memory pressure management

                    // Add data to cache
                    _memoryCache.Set(cacheKey, cachedData, cacheOptions);

                    Statics.Log("GetHekmatShobeUseCase", $"Data cached with {cachedData.Count} items");
                }
                else
                {
                    Statics.Log("GetHekmatShobeUseCase", $"Cache hit - returning {cachedData.Count} items from cache");
                }

                outputPort.Handle(new GenericResponse<GetHekmatShobeResponse>(new GetHekmatShobeResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = cachedData
                }));
            }
            catch (Exception e)
            {
                Statics.Log("GetHekmatShobeUseCase", e);
                outputPort.Handle(new GenericResponse<GetHekmatShobeResponse>(new GetHekmatShobeResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = []
                }));
            }
        }
    }
    #endregion

    #region NewPlanRoom
    public class NewPlanRoomUseCase : INewPlanRoomUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings bbb { get; }
        private readonly IMediator _mediator;
        private readonly IMemoryCache? _memoryCache;

        public NewPlanRoomUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bbb,
            IMediator _mediator,
            IMemoryCache? memoryCache = null
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.bbb = bbb;
            this._mediator = _mediator;
            this._memoryCache = memoryCache;
        }

        public async Task handleAsync(NewPlanRoomRequest message,
            IOutPutPort<GenericResponse<NewPlanRoomResponse>> outputPort)
        {
            try
            {
                if (!message.GeneralHeaders.UserTBL.VerifyUserPermissions("create_meeting"))
                {
                    outputPort.Handle(new GenericResponse<NewPlanRoomResponse>(new NewPlanRoomResponse
                    {
                        Message = "دسترسی ندارید",
                        Status = 400
                    }));
                    return;
                }
                if (!_db.RoomTBLs.Any(e => (e.IDOwnerTBL == message.GeneralHeaders.UserTBL.ID || e.RoomTBLToUserTBLs.Any(r => r.UUIDParticipatorTBL == message.GeneralHeaders.UserTBL.UUID) && e.FriendlyID == message.FriendlyID)))
                {
                    outputPort.Handle(new GenericResponse<NewPlanRoomResponse>(new NewPlanRoomResponse
                    {
                        Message = "دسترسی ندارید",
                        Status = 400
                    }));
                    return;
                }
                var room = _db.RoomTBLs.Where(e => e.FriendlyID == message.FriendlyID).First();

                if (string.IsNullOrWhiteSpace(message.Title))
                {
                    outputPort.Handle(new GenericResponse<NewPlanRoomResponse>(new NewPlanRoomResponse
                    {
                        Message = "موضوع جلسه الزامی است",
                        Status = 400
                    }));
                    return;
                }

                var rawTeachers = message.Teacher ?? "";
                var dbTeachers = _db.UserTBLs.Include(u => u.TeacherMeetings).Where(u => u.Type == MainEntity_Types.USER_TEACHER || (u.TeacherMeetings != null && u.TeacherMeetings.Any())).ToList();
                var matchedTeachers = TeacherNameMatcher.MatchAndFormatTeachers(rawTeachers, dbTeachers);
                string teachersSummary = matchedTeachers.Any() ? string.Join("، ", matchedTeachers.Select(m => m.FormattedDisplayName)) : rawTeachers;

                string? dabirClean = null;
                if (!string.IsNullOrWhiteSpace(message.Dabir) && !message.Dabir.Trim().Equals("null", StringComparison.OrdinalIgnoreCase))
                {
                    var (dabirName, dabirPos) = TeacherNameMatcher.ExtractPosition(message.Dabir);
                    var dabirCore = TeacherNameMatcher.NormalizePersianText(dabirName);
                    dabirClean = string.IsNullOrWhiteSpace(dabirPos) ? dabirCore : $"{dabirCore}({dabirPos})";
                }

                string bannerURL = "";
                string bannerPresentationURL = "";
                var uploadPath = @"C:\hekmatFiles\img\plan_baner";
                if (!Directory.Exists(uploadPath))
                {
                    Directory.CreateDirectory(uploadPath);
                }
                if (message.Banner != null && message.Banner.Length > 0)
                {
                    var fileExtension = Path.GetExtension(message.Banner.FileName).ToLower();
                    var uniqueFileName = $"{Guid.NewGuid()}{fileExtension}";
                    var filePath = Path.Combine(uploadPath, uniqueFileName);

                    using (var stream = new FileStream(filePath, FileMode.Create))
                    {
                        await message.Banner.CopyToAsync(stream);
                    }
                    var fileLink = $"/img/plan_baner/{uniqueFileName}";
                    bannerURL = Statics.CombinePath(Statics.URLFiles, fileLink);
                }
                if (message.IsBannerAndPresentationSame)
                {
                    bannerPresentationURL = bannerURL;
                }
                else if (message.BannerPresentation != null && message.BannerPresentation.Length > 0)
                {
                    var fileExtension = Path.GetExtension(message.BannerPresentation.FileName).ToLower();
                    var uniqueFileName = $"{Guid.NewGuid()}{fileExtension}";
                    var filePath = Path.Combine(uploadPath, uniqueFileName);

                    using (var stream = new FileStream(filePath, FileMode.Create))
                    {
                        await message.BannerPresentation.CopyToAsync(stream);
                    }
                    var fileLink = $"/img/plan_baner/{uniqueFileName}";
                    bannerPresentationURL = Statics.CombinePath(Statics.URLFiles, fileLink);
                }

                var trimmedTitle = message.Title.Trim();
                var nowUtc = DateTime.UtcNow;

                // 1. Check if an upcoming meeting with the exact same subject already exists in database
                var existingPlan = _db.RoomTBLPlanTBLs
                    .Include(p => p.RoomTBL)
                    .Where(p => p.IDRoomTBL == room.ID
                             && p.Title != null
                             && (p.Title == trimmedTitle || p.Title == message.Title)
                             && p.StartDate.HasValue
                             && p.StartDate.Value > nowUtc
                             && (p.Status == MainEntity_Status.Enabled || p.Status == MainEntity_Status.MEETING_STARTED_LATER)
                             && (int)p.Status != -400 && (int)p.Type != -400 && p.Type != MainEntity_Types.PLAN_DELETED)
                    .OrderByDescending(p => p.StartDate)
                    .FirstOrDefault();

                if (existingPlan == null)
                {
                    existingPlan = _db.RoomTBLPlanTBLs
                        .Include(p => p.RoomTBL)
                        .Where(p => p.Title != null
                                 && (p.Title == trimmedTitle || p.Title == message.Title)
                                 && p.StartDate.HasValue
                                 && p.StartDate.Value > nowUtc
                                 && (p.Status == MainEntity_Status.Enabled || p.Status == MainEntity_Status.MEETING_STARTED_LATER)
                                 && (int)p.Status != -400 && (int)p.Type != -400 && p.Type != MainEntity_Types.PLAN_DELETED)
                        .OrderByDescending(p => p.StartDate)
                        .FirstOrDefault();
                }

                if (existingPlan != null)
                {
                    bool hasNewBanner = message.Banner != null && message.Banner.Length > 0;
                    bool hasNewPresentation = !message.IsBannerAndPresentationSame && message.BannerPresentation != null && message.BannerPresentation.Length > 0;

                    bool isDateIdentical = existingPlan.StartDate.HasValue && Math.Abs((existingPlan.StartDate.Value - message.StartDate).TotalSeconds) < 60;
                    bool isTeachersIdentical = string.Equals(TeacherNameMatcher.NormalizePersianText(existingPlan.Teachers), TeacherNameMatcher.NormalizePersianText(teachersSummary), StringComparison.OrdinalIgnoreCase);
                    bool isDabirIdentical = string.Equals(TeacherNameMatcher.NormalizePersianText(existingPlan.Dabir), TeacherNameMatcher.NormalizePersianText(dabirClean), StringComparison.OrdinalIgnoreCase);
                    bool isRoomIdentical = existingPlan.IDRoomTBL == room.ID;

                    // If all information is completely identical, do NOT update; return duplicate status (409 Conflict)
                    if (!hasNewBanner && !hasNewPresentation && isDateIdentical && isTeachersIdentical && isDabirIdentical && isRoomIdentical)
                    {
                        var (dupTehranDate, dupTehranTime, dupTehranFormatted) = PlanTimeHelper.ToTehranJalaliStrings(existingPlan.StartDate.Value);
                        var dupTehranDt = PlanTimeHelper.ToTehranDateTime(existingPlan.StartDate.Value);

                        outputPort.Handle(new GenericResponse<NewPlanRoomResponse>(new NewPlanRoomResponse
                        {
                            Message = "جلسه با این موضوع و مشخصات از قبل در سامانه وجود دارد (تکراری است) و نیازی به تغییر ندارد",
                            Status = 409,
                            Data = new
                            {
                                PlanID = existingPlan.ID,
                                RoomFriendlyID = existingPlan.RoomTBL?.FriendlyID ?? room.FriendlyID,
                                Title = existingPlan.Title,
                                Teachers = existingPlan.Teachers,
                                Dabir = existingPlan.Dabir,
                                StartDateUtc = existingPlan.StartDate,
                                StartDate = dupTehranDt,
                                Date = dupTehranDate,
                                Time = dupTehranTime,
                                StartDateJalali = dupTehranDate,
                                StartTimeTehran = dupTehranTime,
                                StartAtTehran = dupTehranFormatted,
                                IsDuplicate = true,
                                Explain = existingPlan.Explain
                            }
                        }));
                        return;
                    }

                    // Information changed -> Update existing record
                    var originalRoomId = existingPlan.IDRoomTBL;
                    var originalRoomFriendlyId = existingPlan.RoomTBL?.FriendlyID;

                    existingPlan.IDRoomTBL = room.ID;
                    existingPlan.Title = trimmedTitle;
                    existingPlan.StartDate = message.StartDate;
                    existingPlan.Teachers = teachersSummary;
                    existingPlan.Dabir = dabirClean;
                    if (!string.IsNullOrWhiteSpace(bannerPresentationURL))
                    {
                        existingPlan.PresentationFileURL = bannerPresentationURL;
                    }

                    // In Explain, record exact update timestamp
                    var updateTimeUtc = DateTime.UtcNow;
                    var (updDate, updTime, updFormatted) = PlanTimeHelper.ToTehranJalaliStrings(updateTimeUtc);
                    existingPlan.Explain = $"به‌روزرسانی در تاریخ {updDate} ساعت {updTime} (UTC: {updateTimeUtc:yyyy-MM-ddTHH:mm:ssZ})";

                    if (!string.IsNullOrWhiteSpace(bannerURL))
                    {
                        var slide = _db.SlideshowTBL.FirstOrDefault(s => s.Href == $"/rooms/{room.FriendlyID}/join" && s.Name == existingPlan.Title)
                            ?? _db.SlideshowTBL.FirstOrDefault(s => s.Name == existingPlan.Title);
                        if (slide != null)
                        {
                            slide.Path = bannerURL.Replace(Statics.URLFiles, "");
                            slide.DateExpire = existingPlan.StartDate.Value.AddHours(5);
                            slide.Href = $"/rooms/{room.FriendlyID}/join";
                        }
                        else
                        {
                            _db.SlideshowTBL.Add(new SlideshowTBL
                            {
                                DateExpire = existingPlan.StartDate.Value.AddHours(5),
                                Href = $"/rooms/{room.FriendlyID}/join",
                                Name = existingPlan.Title,
                                Path = bannerURL.Replace(Statics.URLFiles, ""),
                                Position = 2,
                                Type = MainEntity_Types.Normal,
                                Status = MainEntity_Status.Enabled
                            });
                        }
                    }

                    _db.RoomTBLPlanTBLs.Update(existingPlan);
                    await _db.SaveChangesAsync();

                    // Invalidate caches
                    await InvalidatePlanAndRoomCaches(room.ID, room.FriendlyID, originalRoomId, originalRoomFriendlyId);

                    var (tehranDate, tehranTime, tehranFormatted) = PlanTimeHelper.ToTehranJalaliStrings(message.StartDate);
                    var tehranDt = PlanTimeHelper.ToTehranDateTime(message.StartDate);

                    outputPort.Handle(new GenericResponse<NewPlanRoomResponse>(new NewPlanRoomResponse
                    {
                        Message = "جلسه از قبل وجود داشت و اطلاعات جدید با موفقیت به‌روزرسانی شد",
                        Status = 200,
                        Data = new
                        {
                            PlanID = existingPlan.ID,
                            RoomFriendlyID = room.FriendlyID,
                            Title = existingPlan.Title,
                            Teachers = existingPlan.Teachers,
                            Dabir = existingPlan.Dabir,
                            StartDateUtc = message.StartDate,
                            StartDate = tehranDt,
                            Date = tehranDate,
                            Time = tehranTime,
                            StartDateJalali = tehranDate,
                            StartTimeTehran = tehranTime,
                            StartAtTehran = tehranFormatted,
                            BannerURL = bannerURL,
                            IsUpdated = true,
                            Explain = existingPlan.Explain
                        }
                    }));
                    return;
                }

                // If not found, insert brand new plan
                var plan = new RoomTBLPlanTBL
                {
                    IDRoomTBL = room.ID,
                    StartDate = message.StartDate,
                    Status = MainEntity_Status.Enabled,
                    Type = MainEntity_Types.PLAN_WITH_CERT,
                    Teachers = teachersSummary,
                    Dabir = dabirClean,
                    Title = trimmedTitle,
                    PresentationFileURL = bannerPresentationURL,
                    DateInsert = DateTime.UtcNow
                };

                _db.RoomTBLPlanTBLs.Add(plan);
                if (!string.IsNullOrWhiteSpace(bannerURL))
                {
                    _db.SlideshowTBL.Add(new SlideshowTBL
                    {
                        DateExpire = plan.StartDate.Value.AddHours(5),
                        Href = $"/rooms/{room.FriendlyID}/join",
                        Name = plan.Title,
                        Path = bannerURL.Replace(Statics.URLFiles, ""),
                        Position = 2,
                        Type = MainEntity_Types.Normal,
                        Status = MainEntity_Status.Enabled
                    });
                }
                await _db.SaveChangesAsync();

                // Invalidate caches
                await InvalidatePlanAndRoomCaches(room.ID, room.FriendlyID, null, null);

                var (newTehranDate, newTehranTime, newTehranFormatted) = PlanTimeHelper.ToTehranJalaliStrings(message.StartDate);
                var newTehranDt = PlanTimeHelper.ToTehranDateTime(message.StartDate);

                outputPort.Handle(new GenericResponse<NewPlanRoomResponse>(new NewPlanRoomResponse
                {
                    Message = "جلسه با موفقیت تنظیم شد",
                    Status = 200,
                    Data = new
                    {
                        PlanID = plan.ID,
                        RoomFriendlyID = room.FriendlyID,
                        Title = plan.Title,
                        Teachers = plan.Teachers,
                        Dabir = plan.Dabir,
                        StartDateUtc = message.StartDate,
                        StartDate = newTehranDt,
                        Date = newTehranDate,
                        Time = newTehranTime,
                        StartDateJalali = newTehranDate,
                        StartTimeTehran = newTehranTime,
                        StartAtTehran = newTehranFormatted,
                        BannerURL = bannerURL
                    }
                }));
            }
            catch (Exception e)
            {
                Statics.Log("NewPlanRoomUseCase", e.Message);
                outputPort.Handle(new GenericResponse<NewPlanRoomResponse>(new NewPlanRoomResponse
                {
                    Message = "خطای غیرمنتظره در سرور: " + e.Message,
                    Status = 500
                }));
            }
        }

        private async Task InvalidatePlanAndRoomCaches(long roomId, string roomFriendlyId, long? originalRoomId, string? originalRoomFriendlyId)
        {
            try
            {
                if (_memoryCache != null)
                {
                    _memoryCache.Remove($"HekmatShobeList{roomFriendlyId}");
                    _memoryCache.Remove("PlanRoomPublic");
                    _memoryCache.Remove("LatestMeetings");
                    if (!string.IsNullOrWhiteSpace(originalRoomFriendlyId) && originalRoomFriendlyId != roomFriendlyId)
                    {
                        _memoryCache.Remove($"HekmatShobeList{originalRoomFriendlyId}");
                    }
                }

                // Invalidate and rebuild plan caches
                await _mediator.Publish(new PlanUpdateEvent
                {
                    FriendlyID = roomFriendlyId,
                    Action = "update"
                });

                // Invalidate public and all rooms caches
                await _mediator.Publish(new RoomUpdatedEvent
                {
                    RoomId = roomId,
                    Action = "update"
                });

                if (originalRoomId.HasValue && originalRoomId.Value != roomId)
                {
                    if (!string.IsNullOrWhiteSpace(originalRoomFriendlyId))
                    {
                        await _mediator.Publish(new PlanUpdateEvent
                        {
                            FriendlyID = originalRoomFriendlyId,
                            Action = "update"
                        });
                    }

                    await _mediator.Publish(new RoomUpdatedEvent
                    {
                        RoomId = originalRoomId.Value,
                        Action = "update"
                    });
                }
            }
            catch (Exception ex)
            {
                Statics.Log("NewPlanRoomUseCase.CacheInvalidation", ex.Message);
            }
        }
    }
    #endregion

    #region BotNewPlanRoom
    public class BotNewPlanRoomUseCase : IBotNewPlanRoomUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings bbb { get; }
        private readonly IMediator _mediator;
        private readonly IConfiguration _configuration;
        private readonly IMemoryCache? _memoryCache;

        public BotNewPlanRoomUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bbb,
            IMediator mediator,
            IMemoryCache? memoryCache = null)
        {
            _db = repository;
            _configuration = configuration;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.bbb = bbb;
            _mediator = mediator;
            _memoryCache = memoryCache;
        }

        public async Task handleAsync(BotNewPlanRoomRequest message,
            IOutPutPort<GenericResponse<BotNewPlanRoomResponse>> outputPort)
        {
            try
            {
                string secretFromHeader = "";
                if (message.GeneralHeaders != null && !string.IsNullOrWhiteSpace(message.GeneralHeaders.JWTMeetingToken))
                {
                    secretFromHeader = message.GeneralHeaders.JWTMeetingToken;
                }

                const string expectedBotSecret = "xXxxXxXXxXXxXxTokenSecret@1239988mfaMgfo";
                bool isSecretValid = (!string.IsNullOrWhiteSpace(message.Secret) && message.Secret.Trim() == expectedBotSecret)
                    || (!string.IsNullOrWhiteSpace(secretFromHeader) && secretFromHeader.Trim() == expectedBotSecret)
                    || (_configuration["Bot:Secret"] != null && message.Secret == _configuration["Bot:Secret"]);

                bool isUserAuthorized = message.GeneralHeaders?.UserTBL != null &&
                    (message.GeneralHeaders.UserTBL.VerifyUserPermissions("create_meeting") ||
                     message.GeneralHeaders.UserTBL.Type == MainEntity_Types.USER_ADMIN ||
                     message.GeneralHeaders.UserTBL.Type == MainEntity_Types.USER_ADMINSTRATOR);

                if (!isSecretValid && !isUserAuthorized)
                {
                    outputPort.Handle(new GenericResponse<BotNewPlanRoomResponse>(new BotNewPlanRoomResponse
                    {
                        Message = "دسترسی غیرمجاز. کلید احراز هویت ربات یا توکن مدیریت نامعتبر است",
                        Status = 401
                    }));
                    return;
                }

                if (string.IsNullOrWhiteSpace(message.Title))
                {
                    outputPort.Handle(new GenericResponse<BotNewPlanRoomResponse>(new BotNewPlanRoomResponse
                    {
                        Message = "موضوع جلسه الزامی است",
                        Status = 400
                    }));
                    return;
                }

                string? roomIdentifier = !string.IsNullOrWhiteSpace(message.FriendlyID)
                    ? message.FriendlyID
                    : (!string.IsNullOrWhiteSpace(message.RoomId)
                        ? message.RoomId
                        : message.Room);

                RoomTBL? room = null;
                if (!string.IsNullOrWhiteSpace(roomIdentifier))
                {
                    var cleanId = roomIdentifier.Trim();
                    // 1. By FriendlyID (e.g. "jtb-a8e-ydl-05b")
                    room = _db.RoomTBLs.FirstOrDefault(e => e.FriendlyID == cleanId);

                    // 2. By numeric ID if integer
                    if (room == null && long.TryParse(cleanId, out var numId))
                    {
                        room = _db.RoomTBLs.FirstOrDefault(e => e.ID == numId);
                    }

                    // 3. By Room Title
                    if (room == null)
                    {
                        room = _db.RoomTBLs.FirstOrDefault(e => e.Title.Contains(cleanId) && e.Status == MainEntity_Status.Enabled);
                    }
                }

                if (room == null)
                {
                    room = _db.RoomTBLs.FirstOrDefault(e => e.FriendlyID == "jtb-a8e-ydl-05b")
                        ?? _db.RoomTBLs.FirstOrDefault(e => e.IsPublicRoom && e.Status == MainEntity_Status.Enabled)
                        ?? _db.RoomTBLs.FirstOrDefault(e => e.Status == MainEntity_Status.Enabled);
                }

                if (room == null)
                {
                    outputPort.Handle(new GenericResponse<BotNewPlanRoomResponse>(new BotNewPlanRoomResponse
                    {
                        Message = "اتاق مورد نظر یافت نشد",
                        Status = 400
                    }));
                    return;
                }

                var (dateSuccess, utcDateTime, dateError) = TeacherNameMatcher.ParseJalaliDateTime(message.Date, message.Time);
                if (!dateSuccess)
                {
                    outputPort.Handle(new GenericResponse<BotNewPlanRoomResponse>(new BotNewPlanRoomResponse
                    {
                        Message = dateError,
                        Status = 400
                    }));
                    return;
                }

                var rawTeachers = !string.IsNullOrWhiteSpace(message.Teachers) ? message.Teachers : (message.Teacher ?? "");
                var dbTeachers = _db.UserTBLs.Include(u => u.TeacherMeetings).Where(u => u.Type == MainEntity_Types.USER_TEACHER || (u.TeacherMeetings != null && u.TeacherMeetings.Any())).ToList();
                var matchedTeachers = TeacherNameMatcher.MatchAndFormatTeachers(rawTeachers, dbTeachers);

                string teachersSummary = string.Join("، ", matchedTeachers.Select(m => m.FormattedDisplayName));
                string teachersJson = JsonConvert.SerializeObject(matchedTeachers.Select(m => new { name = m.FormattedDisplayName, id = m.Id }));

                string? dabirClean = null;
                if (!string.IsNullOrWhiteSpace(message.Dabir) && !message.Dabir.Trim().Equals("null", StringComparison.OrdinalIgnoreCase))
                {
                    var (dabirName, dabirPos) = TeacherNameMatcher.ExtractPosition(message.Dabir);
                    var dabirCore = TeacherNameMatcher.NormalizePersianText(dabirName);
                    dabirClean = string.IsNullOrWhiteSpace(dabirPos) ? dabirCore : $"{dabirCore}({dabirPos})";
                }

                string bannerURL = "";
                string bannerPresentationURL = "";
                var uploadPath = @"C:\hekmatFiles\img\plan_baner";
                if (!Directory.Exists(uploadPath))
                {
                    Directory.CreateDirectory(uploadPath);
                }

                if (message.Banner != null && message.Banner.Length > 0)
                {
                    var fileExtension = Path.GetExtension(message.Banner.FileName).ToLower();
                    var uniqueFileName = $"{Guid.NewGuid()}{fileExtension}";
                    var filePath = Path.Combine(uploadPath, uniqueFileName);

                    using (var stream = new FileStream(filePath, FileMode.Create))
                    {
                        await message.Banner.CopyToAsync(stream);
                    }
                    var fileLink = $"/img/plan_baner/{uniqueFileName}";
                    bannerURL = Statics.CombinePath(Statics.URLFiles, fileLink);
                }

                if (message.IsBannerAndPresentationSame)
                {
                    bannerPresentationURL = bannerURL;
                }
                else if (message.BannerPresentation != null && message.BannerPresentation.Length > 0)
                {
                    var fileExtension = Path.GetExtension(message.BannerPresentation.FileName).ToLower();
                    var uniqueFileName = $"{Guid.NewGuid()}{fileExtension}";
                    var filePath = Path.Combine(uploadPath, uniqueFileName);

                    using (var stream = new FileStream(filePath, FileMode.Create))
                    {
                        await message.BannerPresentation.CopyToAsync(stream);
                    }
                    var fileLink = $"/img/plan_baner/{uniqueFileName}";
                    bannerPresentationURL = Statics.CombinePath(Statics.URLFiles, fileLink);
                }

                var trimmedTitle = message.Title.Trim();
                var nowUtc = DateTime.UtcNow;

                // 1. Check if an upcoming meeting with the exact same subject already exists in database
                var existingPlan = _db.RoomTBLPlanTBLs
                    .Include(p => p.RoomTBL)
                    .Where(p => p.IDRoomTBL == room.ID
                             && p.Title != null
                             && p.Title.Trim() == trimmedTitle
                             && p.StartDate.HasValue
                             && p.StartDate.Value > nowUtc
                             && (p.Status == MainEntity_Status.Enabled || p.Status == MainEntity_Status.MEETING_STARTED_LATER)
                             && (int)p.Status != -400 && (int)p.Type != -400 && p.Type != MainEntity_Types.PLAN_DELETED)
                    .OrderByDescending(p => p.StartDate)
                    .FirstOrDefault();

                if (existingPlan == null)
                {
                    existingPlan = _db.RoomTBLPlanTBLs
                        .Include(p => p.RoomTBL)
                        .Where(p => p.Title != null
                                 && p.Title.Trim() == trimmedTitle
                                 && p.StartDate.HasValue
                                 && p.StartDate.Value > nowUtc
                                 && (p.Status == MainEntity_Status.Enabled || p.Status == MainEntity_Status.MEETING_STARTED_LATER)
                                 && (int)p.Status != -400 && (int)p.Type != -400 && p.Type != MainEntity_Types.PLAN_DELETED)
                        .OrderByDescending(p => p.StartDate)
                        .FirstOrDefault();
                }

                if (existingPlan != null)
                {
                    bool hasNewBanner = message.Banner != null && message.Banner.Length > 0;
                    bool hasNewPresentation = !message.IsBannerAndPresentationSame && message.BannerPresentation != null && message.BannerPresentation.Length > 0;

                    bool isDateIdentical = existingPlan.StartDate.HasValue && Math.Abs((existingPlan.StartDate.Value - utcDateTime).TotalSeconds) < 60;
                    bool isTeachersIdentical = string.Equals((existingPlan.Teachers ?? "").Trim(), (teachersSummary ?? "").Trim(), StringComparison.Ordinal);
                    bool isDabirIdentical = string.Equals((existingPlan.Dabir ?? "").Trim(), (dabirClean ?? "").Trim(), StringComparison.Ordinal);
                    bool isRoomIdentical = existingPlan.IDRoomTBL == room.ID;

                    // If all information is completely identical, do NOT update; return duplicate status (409 Conflict)
                    if (!hasNewBanner && !hasNewPresentation && isDateIdentical && isTeachersIdentical && isDabirIdentical && isRoomIdentical)
                    {
                        var (dupTehranDate, dupTehranTime, dupTehranFormatted) = PlanTimeHelper.ToTehranJalaliStrings(existingPlan.StartDate.Value);
                        var dupTehranDt = PlanTimeHelper.ToTehranDateTime(existingPlan.StartDate.Value);

                        outputPort.Handle(new GenericResponse<BotNewPlanRoomResponse>(new BotNewPlanRoomResponse
                        {
                            Message = "جلسه با این موضوع و مشخصات از قبل در سامانه وجود دارد (تکراری است) و نیازی به تغییر ندارد",
                            Status = 409,
                            Data = new
                            {
                                PlanID = existingPlan.ID,
                                RoomFriendlyID = existingPlan.RoomTBL?.FriendlyID ?? room.FriendlyID,
                                Title = existingPlan.Title,
                                Teachers = existingPlan.Teachers,
                                TeachersJson = teachersJson,
                                Dabir = existingPlan.Dabir,
                                StartDateUtc = existingPlan.StartDate,
                                StartDate = dupTehranDt,
                                Date = dupTehranDate,
                                Time = dupTehranTime,
                                StartDateJalali = dupTehranDate,
                                StartTimeTehran = dupTehranTime,
                                StartAtTehran = dupTehranFormatted,
                                IsDuplicate = true,
                                Explain = existingPlan.Explain
                            }
                        }));
                        return;
                    }

                    // Information has changed -> Update existing record
                    var originalRoomId = existingPlan.IDRoomTBL;
                    var originalRoomFriendlyId = existingPlan.RoomTBL?.FriendlyID;

                    existingPlan.IDRoomTBL = room.ID;
                    existingPlan.Title = trimmedTitle;
                    existingPlan.StartDate = utcDateTime;
                    existingPlan.Teachers = teachersSummary;
                    existingPlan.Dabir = dabirClean;
                    if (!string.IsNullOrWhiteSpace(bannerPresentationURL))
                    {
                        existingPlan.PresentationFileURL = bannerPresentationURL;
                    }

                    // Record exact update timestamp in Explain
                    var updateTimeUtc = DateTime.UtcNow;
                    var (updDate, updTime, updFormatted) = PlanTimeHelper.ToTehranJalaliStrings(updateTimeUtc);
                    existingPlan.Explain = $"به‌روزرسانی در تاریخ {updDate} ساعت {updTime} (UTC: {updateTimeUtc:yyyy-MM-ddTHH:mm:ssZ})";

                    if (!string.IsNullOrWhiteSpace(bannerURL))
                    {
                        var slide = _db.SlideshowTBL.FirstOrDefault(s => s.Href == $"/rooms/{room.FriendlyID}/join" && s.Name == existingPlan.Title)
                            ?? _db.SlideshowTBL.FirstOrDefault(s => s.Name == existingPlan.Title);
                        if (slide != null)
                        {
                            slide.Path = bannerURL.Replace(Statics.URLFiles, "");
                            slide.DateExpire = existingPlan.StartDate.Value.AddHours(5);
                            slide.Href = $"/rooms/{room.FriendlyID}/join";
                        }
                        else
                        {
                            _db.SlideshowTBL.Add(new SlideshowTBL
                            {
                                DateExpire = existingPlan.StartDate.Value.AddHours(5),
                                Href = $"/rooms/{room.FriendlyID}/join",
                                Name = existingPlan.Title,
                                Path = bannerURL.Replace(Statics.URLFiles, ""),
                                Position = 2,
                                Type = MainEntity_Types.Normal,
                                Status = MainEntity_Status.Enabled
                            });
                        }
                    }

                    _db.RoomTBLPlanTBLs.Update(existingPlan);
                    _db.SaveChanges();

                    // Invalidate caches: both plans cache and public rooms cache
                    await InvalidatePlanAndRoomCaches(room.ID, room.FriendlyID, originalRoomId, originalRoomFriendlyId);

                    var (tehranDate, tehranTime, tehranFormatted) = PlanTimeHelper.ToTehranJalaliStrings(utcDateTime);
                    var tehranDt = PlanTimeHelper.ToTehranDateTime(utcDateTime);

                    outputPort.Handle(new GenericResponse<BotNewPlanRoomResponse>(new BotNewPlanRoomResponse
                    {
                        Message = "جلسه از قبل وجود داشت و اطلاعات جدید با موفقیت به‌روزرسانی شد",
                        Status = 200,
                        Data = new
                        {
                            PlanID = existingPlan.ID,
                            RoomFriendlyID = room.FriendlyID,
                            Title = existingPlan.Title,
                            Teachers = existingPlan.Teachers,
                            TeachersJson = teachersJson,
                            Dabir = existingPlan.Dabir,
                            StartDateUtc = utcDateTime,
                            StartDate = tehranDt,
                            Date = tehranDate,
                            Time = tehranTime,
                            StartDateJalali = tehranDate,
                            StartTimeTehran = tehranTime,
                            StartAtTehran = tehranFormatted,
                            BannerURL = bannerURL,
                            MatchedTeachers = matchedTeachers,
                            IsUpdated = true,
                            Explain = existingPlan.Explain
                        }
                    }));
                    return;
                }

                // If not found in database, insert brand new plan
                var plan = new RoomTBLPlanTBL
                {
                    IDRoomTBL = room.ID,
                    StartDate = utcDateTime,
                    Status = MainEntity_Status.Enabled,
                    Type = MainEntity_Types.PLAN_WITH_CERT,
                    Teachers = teachersSummary,
                    Dabir = dabirClean,
                    Title = trimmedTitle,
                    PresentationFileURL = bannerPresentationURL,
                    DateInsert = DateTime.UtcNow
                };

                _db.RoomTBLPlanTBLs.Add(plan);

                if (!string.IsNullOrWhiteSpace(bannerURL))
                {
                    _db.SlideshowTBL.Add(new SlideshowTBL
                    {
                        DateExpire = plan.StartDate.Value.AddHours(5),
                        Href = $"/rooms/{room.FriendlyID}/join",
                        Name = plan.Title,
                        Path = bannerURL.Replace(Statics.URLFiles, ""),
                        Position = 2,
                        Type = MainEntity_Types.Normal,
                        Status = MainEntity_Status.Enabled
                    });
                }

                _db.SaveChanges();

                // Invalidate caches for new plan
                await InvalidatePlanAndRoomCaches(room.ID, room.FriendlyID, null, null);

                var (newTehranDate, newTehranTime, newTehranFormatted) = PlanTimeHelper.ToTehranJalaliStrings(utcDateTime);
                var newTehranDt = PlanTimeHelper.ToTehranDateTime(utcDateTime);

                outputPort.Handle(new GenericResponse<BotNewPlanRoomResponse>(new BotNewPlanRoomResponse
                {
                    Message = "جلسه با موفقیت تنظیم شد",
                    Status = 200,
                    Data = new
                    {
                        PlanID = plan.ID,
                        RoomFriendlyID = room.FriendlyID,
                        Title = plan.Title,
                        Teachers = plan.Teachers,
                        TeachersJson = teachersJson,
                        Dabir = plan.Dabir,
                        StartDateUtc = utcDateTime,
                        StartDate = newTehranDt,
                        Date = newTehranDate,
                        Time = newTehranTime,
                        StartDateJalali = newTehranDate,
                        StartTimeTehran = newTehranTime,
                        StartAtTehran = newTehranFormatted,
                        BannerURL = bannerURL,
                        MatchedTeachers = matchedTeachers
                    }
                }));
            }
            catch (Exception e)
            {
                Statics.Log("BotNewPlanRoomUseCase", e.Message);
                outputPort.Handle(new GenericResponse<BotNewPlanRoomResponse>(new BotNewPlanRoomResponse
                {
                    Message = "خطای غیرمنتظره در سرور: " + e.Message,
                    Status = 500
                }));
            }
        }

        private async Task InvalidatePlanAndRoomCaches(long roomId, string roomFriendlyId, long? originalRoomId, string? originalRoomFriendlyId)
        {
            try
            {
                if (_memoryCache != null)
                {
                    _memoryCache.Remove($"HekmatShobeList{roomFriendlyId}");
                    _memoryCache.Remove("PlanRoomPublic");
                    _memoryCache.Remove("LatestMeetings");
                    if (!string.IsNullOrWhiteSpace(originalRoomFriendlyId) && originalRoomFriendlyId != roomFriendlyId)
                    {
                        _memoryCache.Remove($"HekmatShobeList{originalRoomFriendlyId}");
                    }
                }

                // Invalidate and rebuild plan caches
                await _mediator.Publish(new PlanUpdateEvent
                {
                    FriendlyID = roomFriendlyId,
                    Action = "update"
                });

                // Invalidate public and all rooms caches
                await _mediator.Publish(new RoomUpdatedEvent
                {
                    RoomId = roomId,
                    Action = "update"
                });

                if (originalRoomId.HasValue && originalRoomId.Value != roomId)
                {
                    if (!string.IsNullOrWhiteSpace(originalRoomFriendlyId))
                    {
                        await _mediator.Publish(new PlanUpdateEvent
                        {
                            FriendlyID = originalRoomFriendlyId,
                            Action = "update"
                        });
                    }

                    await _mediator.Publish(new RoomUpdatedEvent
                    {
                        RoomId = originalRoomId.Value,
                        Action = "update"
                    });
                }
            }
            catch (Exception ex)
            {
                Statics.Log("BotNewPlanRoomUseCase.CacheInvalidation", ex.Message);
            }
        }
    }
    #endregion

    #region UpdatePlanRoom
    public class UpdatePlanRoomUseCase : IUpdatePlanRoomUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IMediator _mediator;

        public UpdatePlanRoomUseCase(IDBContext repository,
            IConfiguration configuration,
            IMediator mediator)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            _mediator = mediator;
        }

        public async Task handleAsync(UpdatePlanRoomRequest message,
            IOutPutPort<GenericResponse<UpdatePlanRoomResponse>> outputPort)
        {
            try
            {
                var plan = _db.RoomTBLPlanTBLs.Include(p => p.RoomTBL).FirstOrDefault(p => p.ID == message.IDPlan);
                if (plan == null)
                {
                    outputPort.Handle(new GenericResponse<UpdatePlanRoomResponse>(new UpdatePlanRoomResponse
                    {
                        Message = "جلسه مورد نظر یافت نشد",
                        Status = 404
                    }));
                    return;
                }

                var user = message.GeneralHeaders?.UserTBL;
                bool hasAccess = user != null &&
                    (plan.RoomTBL.IDOwnerTBL == user.ID ||
                     user.VerifyUserPermissions("edit_meeting") ||
                     user.VerifyUserPermissions("manage_admins") ||
                     user.Type == MainEntity_Types.USER_ADMIN ||
                     user.Type == MainEntity_Types.USER_ADMINSTRATOR);

                if (!hasAccess)
                {
                    outputPort.Handle(new GenericResponse<UpdatePlanRoomResponse>(new UpdatePlanRoomResponse
                    {
                        Message = "دسترسی ندارید",
                        Status = 403
                    }));
                    return;
                }

                if (!string.IsNullOrWhiteSpace(message.Title))
                {
                    plan.Title = message.Title.Trim();
                }

                var rawTeachers = !string.IsNullOrWhiteSpace(message.Teachers) ? message.Teachers : message.Teacher;
                if (!string.IsNullOrWhiteSpace(rawTeachers))
                {
                    var dbTeachers = _db.UserTBLs.Include(u => u.TeacherMeetings).Where(u => u.Type == MainEntity_Types.USER_TEACHER || (u.TeacherMeetings != null && u.TeacherMeetings.Any())).ToList();
                    var matched = TeacherNameMatcher.MatchAndFormatTeachers(rawTeachers, dbTeachers);
                    plan.Teachers = string.Join("، ", matched.Select(m => m.FormattedDisplayName));
                }

                if (message.Dabir != null)
                {
                    if (string.IsNullOrWhiteSpace(message.Dabir) || message.Dabir.Trim().Equals("null", StringComparison.OrdinalIgnoreCase))
                    {
                        plan.Dabir = null;
                    }
                    else
                    {
                        var (dabirName, dabirPos) = TeacherNameMatcher.ExtractPosition(message.Dabir);
                        var dabirCore = TeacherNameMatcher.NormalizePersianText(dabirName);
                        plan.Dabir = string.IsNullOrWhiteSpace(dabirPos) ? dabirCore : $"{dabirCore}({dabirPos})";
                    }
                }

                if (!string.IsNullOrWhiteSpace(message.Date))
                {
                    var (dateSuccess, utcDate, _) = TeacherNameMatcher.ParseJalaliDateTime(message.Date, message.Time);
                    if (dateSuccess)
                    {
                        plan.StartDate = utcDate;
                    }
                }
                else if (message.StartDate.HasValue)
                {
                    plan.StartDate = message.StartDate.Value;
                }

                var uploadPath = @"C:\hekmatFiles\img\plan_baner";
                if (!Directory.Exists(uploadPath)) Directory.CreateDirectory(uploadPath);

                string? newBannerUrl = null;
                if (message.Banner != null && message.Banner.Length > 0)
                {
                    var fileExtension = Path.GetExtension(message.Banner.FileName).ToLower();
                    var uniqueFileName = $"{Guid.NewGuid()}{fileExtension}";
                    var filePath = Path.Combine(uploadPath, uniqueFileName);

                    using (var stream = new FileStream(filePath, FileMode.Create))
                    {
                        await message.Banner.CopyToAsync(stream);
                    }
                    var fileLink = $"/img/plan_baner/{uniqueFileName}";
                    newBannerUrl = Statics.CombinePath(Statics.URLFiles, fileLink);
                }

                if (message.IsBannerAndPresentationSame && !string.IsNullOrWhiteSpace(newBannerUrl))
                {
                    plan.PresentationFileURL = newBannerUrl;
                }
                else if (message.BannerPresentation != null && message.BannerPresentation.Length > 0)
                {
                    var fileExtension = Path.GetExtension(message.BannerPresentation.FileName).ToLower();
                    var uniqueFileName = $"{Guid.NewGuid()}{fileExtension}";
                    var filePath = Path.Combine(uploadPath, uniqueFileName);

                    using (var stream = new FileStream(filePath, FileMode.Create))
                    {
                        await message.BannerPresentation.CopyToAsync(stream);
                    }
                    var fileLink = $"/img/plan_baner/{uniqueFileName}";
                    plan.PresentationFileURL = Statics.CombinePath(Statics.URLFiles, fileLink);
                }

                _db.RoomTBLPlanTBLs.Update(plan);
                _db.SaveChanges();

                await _mediator.Publish(new PlanUpdateEvent
                {
                    FriendlyID = plan.RoomTBL.FriendlyID,
                    Action = "update"
                });

                var (tehranDate, tehranTime, tehranFormatted) = plan.StartDate.HasValue 
                    ? PlanTimeHelper.ToTehranJalaliStrings(plan.StartDate.Value)
                    : ("", "", "");
                var tehranDt = plan.StartDate.HasValue ? PlanTimeHelper.ToTehranDateTime(plan.StartDate.Value) : (DateTime?)null;

                outputPort.Handle(new GenericResponse<UpdatePlanRoomResponse>(new UpdatePlanRoomResponse
                {
                    Message = "جلسه با موفقیت ویرایش شد",
                    Status = 200,
                    Data = new
                    {
                        PlanID = plan.ID,
                        Title = plan.Title,
                        Teachers = plan.Teachers,
                        Dabir = plan.Dabir,
                        StartDateUtc = plan.StartDate,
                        StartDate = tehranDt,
                        Date = tehranDate,
                        Time = tehranTime,
                        StartDateJalali = tehranDate,
                        StartTimeTehran = tehranTime,
                        StartAtTehran = tehranFormatted
                    }
                }));
            }
            catch (Exception ex)
            {
                Statics.Log("UpdatePlanRoomUseCase", ex.Message);
                outputPort.Handle(new GenericResponse<UpdatePlanRoomResponse>(new UpdatePlanRoomResponse
                {
                    Message = "خطا در ویرایش جلسه: " + ex.Message,
                    Status = 500
                }));
            }
        }
    }
    #endregion

    #region GetPlanRoom
    public class GetPlanRoomUseCase : IGetPlanRoomUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IMemoryCache _memoryCache;
        private readonly IConfiguration _configuration;
        private readonly IMediator _mediator;
        public GetPlanRoomUseCase(IDBContext repository,
            IConfiguration configuration,
            IMediator _mediator,
            IMemoryCache memoryCache)
        {
            _db = repository;
            _configuration = configuration;
            this._mediator = _mediator;
            _memoryCache = memoryCache;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(GetPlanRoomRequest message,
            IOutPutPort<GenericResponse<GetPlanRoomResponse>> outputPort)
        {
            try
            {
                const string expectedBotSecret = "xXxxXxXXxXXxXxTokenSecret@1239988mfaMgfo";
                bool isSecretValid = (!string.IsNullOrWhiteSpace(message.GeneralHeaders?.JWTMeetingToken) && message.GeneralHeaders.JWTMeetingToken.Trim() == expectedBotSecret);

                var user = message.GeneralHeaders?.UserTBL;
                bool isSuperAdmin = user != null && (
                    string.Equals(user.Username, "mohrez", StringComparison.OrdinalIgnoreCase) ||
                    user.Type == MainEntity_Types.USER_ADMINSTRATOR ||
                    user.Type == MainEntity_Types.USER_ADMIN ||
                    user.VerifyUserPermissions("manage_admins") ||
                    user.VerifyUserPermissions("super_admin") ||
                    user.VerifyUserPermissions("admin_all")
                );

                bool isOwnerOrRoomAdmin = user != null && _db.RoomTBLs.Any(e => 
                    e.FriendlyID == message.FriendlyID && 
                    (e.IDOwnerTBL == user.ID || _db.RoomTBLToUserTBLs.Any(r => 
                        (r.FriendlyIDRoomTBL == e.FriendlyID || (r.RoomTBL != null && r.RoomTBL.ID == e.ID)) && 
                        (r.UUIDParticipatorTBL == user.UUID || (r.ParticipatorTBL != null && r.ParticipatorTBL.ID == user.ID)) && 
                        r.Type == MainEntity_Types.ROOMTOUSER_ADMIN &&
                        r.Status != MainEntity_Status.Deactive
                    ))
                );

                bool isPublicRoom = _db.RoomTBLs.Any(e => e.FriendlyID == message.FriendlyID && e.IsPublicRoom);

                if (!isSecretValid && !isSuperAdmin && !isOwnerOrRoomAdmin && !isPublicRoom)
                {
                    outputPort.Handle(new GenericResponse<GetPlanRoomResponse>(new GetPlanRoomResponse
                    {
                        Message = "دسترسی ندارید",
                        Status = 400
                    }));
                    return;
                }
                //Statics.Log("GetPlanRoomUseCase", JsonConvert.SerializeObject(message.GeneralHeaders));

                string cacheKey = @$"HekmatShobeList{message.FriendlyID}";
                List<MiniPlanJSON> cachedData = null;

                // Try to get data from cache only if requested
                if (message.UseCache && _memoryCache.TryGetValue(cacheKey, out List<MiniPlanJSON> memoryData))
                {
                    cachedData = memoryData;
                    Statics.Log("GetPlanRoomUseCase", $"Cache hit - returning {cachedData.Count} items from cache");
                }
                else
                {
                    // Data not in cache or direct fetch requested, retrieve from database
                    Statics.Log("GetPlanRoomUseCase", "Direct database query for plans");

                    var room = _db.RoomTBLs.FirstOrDefault(e => e.FriendlyID == message.FriendlyID);
                    if (room != null)
                    {
                        var list = _db.RoomTBLPlanTBLs.Where(e => e.IDRoomTBL == room.ID
                                    && (e.Status == MainEntity_Status.Enabled || e.Status == MainEntity_Status.MEETING_STARTED_LATER)
                                    && (int)e.Status != -400 && (int)e.Type != -400 && e.Type != MainEntity_Types.PLAN_DELETED
                        ).Include(e => e.RoomTBL)
                            .ToList();

                        cachedData = list.OrderByDescending(e => e.StartDate).Select(e => PlanTimeHelper.MapToMiniPlanJSON(e)).ToList();

                        if (message.UseCache)
                        {
                            var cacheOptions = new MemoryCacheEntryOptions()
                                .SetSlidingExpiration(TimeSpan.FromMinutes(5))
                                .SetAbsoluteExpiration(TimeSpan.FromHours(1))
                                .SetPriority(CacheItemPriority.Normal)
                                .SetSize(1);
                            _memoryCache.Set(cacheKey, cachedData, cacheOptions);
                        }
                    }
                    else
                    {
                        cachedData = new List<MiniPlanJSON>();
                    }
                }

                outputPort.Handle(new GenericResponse<GetPlanRoomResponse>(new GetPlanRoomResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = cachedData
                }));
            }
            catch (Exception e)
            {
                Statics.Log("GetPlanRoomUseCase", e);
                outputPort.Handle(new GenericResponse<GetPlanRoomResponse>(new GetPlanRoomResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = []
                }));
            }
        }
    }
    #endregion

    #region GetPlanRoomPublic
    public class GetPlanRoomPublicUseCase : IGetPlanRoomPublicUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IMemoryCache _memoryCache;
        private readonly IConfiguration _configuration;
        private readonly IMediator _mediator;
        public GetPlanRoomPublicUseCase(IDBContext repository,
            IConfiguration configuration,
            IMediator _mediator,
            IMemoryCache memoryCache)
        {
            _db = repository;
            _configuration = configuration;
            this._mediator = _mediator;
            _memoryCache = memoryCache;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(GetPlanRoomPublicRequest message,
            IOutPutPort<GenericResponse<GetPlanRoomPublicResponse>> outputPort)
        {
            try
            {
                //Statics.Log("GetPlanRoomPublicUseCase", JsonConvert.SerializeObject(message.GeneralHeaders));

                string cacheKey = @$"PlanRoomPublic";

                // Try to get data from cache
                if (!_memoryCache.TryGetValue(cacheKey, out List<MiniPlanJSON> cachedData))
                {
                    // Data not in cache, retrieve from database
                    Statics.Log("GetPlanRoomPublicUseCase", "Cache miss - retrieving from database");

                    var list = _db.RoomTBLPlanTBLs
                        .Where(e => e.StartDate.HasValue && e.StartDate.Value > DateTime.UtcNow && e.RoomTBL.IsPublicRoom
                        && (e.Status == MainEntity_Status.Enabled || e.Status == MainEntity_Status.MEETING_STARTED_LATER)
                        && (int)e.Status != -400 && (int)e.Type != -400 && e.Type != MainEntity_Types.PLAN_DELETED).Include(e => e.RoomTBL).ThenInclude(e => e.OwnerTBL)
                        .ToList();

                    cachedData = list.OrderBy(e => e.StartDate).Select(e => PlanTimeHelper.MapToMiniPlanJSON(e)).ToList();

                    // Configure cache options
                    var cacheOptions = new MemoryCacheEntryOptions()
                        .SetSlidingExpiration(TimeSpan.FromMinutes(5))  // Reset expiration if accessed
                        .SetAbsoluteExpiration(TimeSpan.FromHours(1))     // Absolute expiration time
                        .SetPriority(CacheItemPriority.Normal)            // Cache priority
                        .SetSize(1);                                      // Size for memory pressure management

                    // Add data to cache
                    _memoryCache.Set(cacheKey, cachedData, cacheOptions);

                    Statics.Log("GetPlanRoomPublicUseCase", $"Data cached with {cachedData.Count} items");
                }
                else
                {
                    Statics.Log("GetPlanRoomPublicUseCase", $"Cache hit - returning {cachedData.Count} items from cache");
                }

                outputPort.Handle(new GenericResponse<GetPlanRoomPublicResponse>(new GetPlanRoomPublicResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = cachedData
                }));
            }
            catch (Exception e)
            {
                Statics.Log("GetPlanRoomPublicUseCase", e);
                outputPort.Handle(new GenericResponse<GetPlanRoomPublicResponse>(new GetPlanRoomPublicResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = []
                }));
            }
        }
    }
    #endregion

    #region GetLatestMeetings
    public class GetLatestMeetingsUseCase : IGetLatestMeetingsUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IMemoryCache _memoryCache;
        private readonly IConfiguration _configuration;
        private readonly IMediator _mediator;
        public GetLatestMeetingsUseCase(IDBContext repository,
            IConfiguration configuration,
            IMediator _mediator,
            IMemoryCache memoryCache)
        {
            _db = repository;
            _configuration = configuration;
            this._mediator = _mediator;
            _memoryCache = memoryCache;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(GetLatestMeetingsRequest message,
            IOutPutPort<GenericResponse<GetLatestMeetingsResponse>> outputPort)
        {
            try
            {
                //Statics.Log("GetLatestMeetingsUseCase", JsonConvert.SerializeObject(message.GeneralHeaders));

                string cacheKey = @$"LatestMeetings";

                // Try to get data from cache
                if (!_memoryCache.TryGetValue(cacheKey, out List<MiniPlanJSON> cachedData))
                {
                    // Data not in cache, retrieve from database
                    Statics.Log("GetLatestMeetingsUseCase", "Cache miss - retrieving from database");

                    var list = _db.RoomTBLPlanTBLs.Where(e => e.StartDate.HasValue && !string.IsNullOrEmpty(e.Title) && !string.IsNullOrEmpty(e.Teachers) && e.StartDate.Value <= DateTime.UtcNow && e.RoomTBL.IsPublicRoom
                        && (e.Status == MainEntity_Status.Enabled || e.Status == MainEntity_Status.MEETING_STARTED_LATER)
                        && (int)e.Status != -400 && (int)e.Type != -400 && e.Type != MainEntity_Types.PLAN_DELETED)
                        .Include(e => e.RoomTBL).ThenInclude(e => e.OwnerTBL)
                        .ToList();

                    cachedData = list.OrderByDescending(e => e.StartDate).Select(e => new MiniPlanJSON
                    {
                        Id = e.ID,
                        StartAt = e.StartDate.HasValue ? DateTime.SpecifyKind(e.StartDate.Value, DateTimeKind.Utc) : null,
                        Teacher = e.Teachers,
                        Title = e.Title,
                        Type = (int)e.Type,
                        Status = (int)e.Status,
                        RoomJSON = new MiniRoomJSON
                        {
                            RoomID = e.RoomTBL.FriendlyID,
                            IsSubscribed = e.RoomTBL.IsSubscribed,
                            Title = e.RoomTBL.Title,
                            Avatar = e.RoomTBL.Avatar,
                            Owner = new MiniUserJSON
                            {
                                Fullname = e.RoomTBL.OwnerTBL.GetName(),
                                Username = e.RoomTBL.OwnerTBL.Username,
                            }
                        }
                    }).Take(15).ToList();

                    // Configure cache options
                    var cacheOptions = new MemoryCacheEntryOptions()
                        .SetSlidingExpiration(TimeSpan.FromHours(2))  // Reset expiration if accessed
                        .SetAbsoluteExpiration(TimeSpan.FromDays(1))     // Absolute expiration time
                        .SetPriority(CacheItemPriority.High)            // Cache priority
                        .SetSize(1);                                      // Size for memory pressure management

                    // Add data to cache
                    _memoryCache.Set(cacheKey, cachedData, cacheOptions);

                    Statics.Log("GetLatestMeetingsUseCase", $"Data cached with {cachedData.Count} items");
                }
                else
                {
                    Statics.Log("GetLatestMeetingsUseCase", $"Cache hit - returning {cachedData.Count} items from cache");
                }

                outputPort.Handle(new GenericResponse<GetLatestMeetingsResponse>(new GetLatestMeetingsResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = cachedData
                }));
            }
            catch (Exception e)
            {
                Statics.Log("GetLatestMeetingsUseCase", e);
                outputPort.Handle(new GenericResponse<GetLatestMeetingsResponse>(new GetLatestMeetingsResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = []
                }));
            }
        }
    }
    #endregion

    #region DeletePlanRoom
    public class DeletePlanRoomUseCase : IDeletePlanRoomUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IMemoryCache _memoryCache;
        private readonly IConfiguration _configuration;
        private readonly IMediator _mediator;

        public DeletePlanRoomUseCase(IDBContext repository,
            IConfiguration configuration,
            IMediator _mediator,
            IMemoryCache memoryCache)
        {
            _db = repository;
            _configuration = configuration;
            this._mediator = _mediator;
            _memoryCache = memoryCache;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(DeletePlanRoomRequest message,
            IOutPutPort<GenericResponse<DeletePlanRoomResponse>> outputPort)
        {
            try
            {
                if (!_db.RoomTBLPlanTBLs.Any(e => (e.RoomTBL.IDOwnerTBL == message.GeneralHeaders.UserTBL.ID
                    || e.RoomTBL.RoomTBLToUserTBLs.Any(r => r.UUIDParticipatorTBL == message.GeneralHeaders.UserTBL.UUID)) && e.ID == message.IDPlan) &&
                                !message.GeneralHeaders.UserTBL.VerifyUserPermissions("manage_admins"))
                {
                    outputPort.Handle(new GenericResponse<DeletePlanRoomResponse>(new DeletePlanRoomResponse
                    {
                        Message = "دسترسی ندارید",
                        Status = 400
                    }));
                    return;
                }
                var room = _db.RoomTBLPlanTBLs.Where(e => e.ID == message.IDPlan).Include(e => e.RoomTBL).First();
                room.Status = MainEntity_Status.Delete;

                _db.Update(room);
                _db.SaveChanges();

                await _mediator.Publish(new PlanUpdateEvent
                {
                    FriendlyID = room.RoomTBL.FriendlyID,
                    Action = "delete",

                });
                outputPort.Handle(new GenericResponse<DeletePlanRoomResponse>(new DeletePlanRoomResponse
                {
                    Message = "ok",
                    Status = 200,
                }));
            }

            catch (Exception e)
            {
                Statics.Log("DeletePlanRoomUseCase", e);
                outputPort.Handle(new GenericResponse<DeletePlanRoomResponse>(new DeletePlanRoomResponse
                {
                    Message = "exc",
                    Status = 400,
                }));
            }
        }
    }
    #endregion

    #region NewReservation
    public class NewReservationUseCase : INewReservationUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings bbb { get; }
        private readonly IMediator _mediator;
        private ISendSMS ISendSMS;
        public NewReservationUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bbb,
            ISendSMS ISendSMS,
            IMediator _mediator
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.bbb = bbb;
            this._mediator = _mediator;
            this.ISendSMS = ISendSMS;
        }

        public async Task handleAsync(NewReservationRequest message,
            IOutPutPort<GenericResponse<NewReservationResponse>> outputPort)
        {
            try
            {
                long? id = null;
                if (message.GeneralHeaders.UserTBL != null)
                {
                    id = message.GeneralHeaders.UserTBL.ID;
                }
                //if (!message.GeneralHeaders.UserTBL.VerifyUserPermissions("create_meeting"))
                //{
                //    outputPort.Handle(new GenericResponse<NewReservationResponse>(new NewReservationResponse
                //    {
                //        Message = "دسترسی ندارید",
                //        Status = 400
                //    }));
                //    return;
                //}
                //if (!_db.RoomTBLs.Any(e => e.IDOwnerTBL == message.GeneralHeaders.UserTBL.ID && e.FriendlyID == message.FriendlyID))
                //{
                //    outputPort.Handle(new GenericResponse<NewReservationResponse>(new NewReservationResponse
                //    {
                //        Message = "دسترسی ندارید",
                //        Status = 400
                //    }));
                //    return;
                //}
                var room = _db.RoomTBLPlanTBLs.Include(e => e.RoomTBL).FirstOrDefault(e => e.ID == message.PlanID);
                if (room == null)
                {
                    outputPort.Handle(new GenericResponse<NewReservationResponse>(new NewReservationResponse
                    {
                        Message = "دسترسی ندارید",
                        Status = 400
                    }));
                    return;
                }
                var (verify, phone) = PhoneValidator.Verify(message.Phone);
                if (!verify)
                {
                    outputPort.Handle(new GenericResponse<NewReservationResponse>(new NewReservationResponse
                    {
                        Message = "شماره اشتباه است",
                        Status = 200
                    }));
                    return;
                }
                if (_db.MeetingReservationTBLs.Any(e => e.IDRoomTBLPlanTBL == room.ID && (e.Phone == phone || e.UserNickName == message.Name || e.TokenJWT == message.NationalCode)))
                {

                    outputPort.Handle(new GenericResponse<NewReservationResponse>(new NewReservationResponse
                    {
                        Message = "رزور کردی ",
                        Status = 200
                    }));
                    return;
                }
                _db.MeetingReservationTBLs.Add(new MeetingReservationTBL
                {
                    Status = MainEntity_Status.Enabled,
                    Type = MainEntity_Types.Normal,
                    IDRoomTBLPlanTBL = room.ID,
                    UserNickName = message.Name,
                    IDUserTBL = id,
                    Phone = phone,
                    TokenJWT = message.NationalCode,
                    Explain = $"{message.GeneralHeaders.RequestedIP}###{message.GeneralHeaders.RequestedPage}###{message.GeneralHeaders.RequestedDevice}###{message.GeneralHeaders.Agent}"
                });
                _db.SaveChanges();

                if (_db.MeetingReservationTBLs.Count(e => e.DateInsert.AddHours(12) > DateTime.Now) > 3)
                {
                    outputPort.Handle(new GenericResponse<NewReservationResponse>(new NewReservationResponse
                    {
                        Message = "رزور کردی ",
                        Status = 200
                    }));
                    return;
                }
                await ISendSMS.SendReservation(phone, message.Name, room.RoomTBL.Title, room.Title,
                    Statics.ToEnglishNumbers(room.StartDate.Value.AddHours(-3.5).ToString("HH:mm")), // اختلاف ساعت
                    Statics.ToEnglishNumbers(room.StartDate.Value.AddHours(-3.5 - 1).ToString("yyyy-MM-dd")),//2 ساعت اختلاف ساعته
                    Statics.ToEnglishNumbers(room.StartDate.Value.AddHours(-3.5 - 1).ToString("HH:mm:ss"))
                    );
                outputPort.Handle(new GenericResponse<NewReservationResponse>(new NewReservationResponse
                {
                    Message = "fixed",
                    Status = 200,
                }));

            }
            catch (Exception e)
            {
                Statics.Log("NewReservationUseCase", e.Message);
            }

        }
    }
    #endregion

    #region GetReservation
    public class GetReservationUseCase : IGetReservationUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private IBBBGetMeetings bbb { get; }
        private readonly IMediator _mediator;

        public GetReservationUseCase(IDBContext repository,
            IConfiguration configuration,
            IBBBGetMeetings bbb,
            IMediator _mediator
            )
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.bbb = bbb;
            this._mediator = _mediator;
        }

        public async Task handleAsync(GetReservationRequest message,
            IOutPutPort<GenericResponse<GetReservationResponse>> outputPort)
        {
            try
            {
                long? id = null;
                if (message.GeneralHeaders.UserTBL != null)
                {
                    id = message.GeneralHeaders.UserTBL.ID;
                }
                //if (!message.GeneralHeaders.UserTBL.VerifyUserPermissions("create_meeting"))
                //{
                //    outputPort.Handle(new GenericResponse<GetReservationResponse>(new GetReservationResponse
                //    {
                //        Message = "دسترسی ندارید",
                //        Status = 400
                //    }));
                //    return;
                //}
                //if (!_db.RoomTBLs.Any(e => e.IDOwnerTBL == message.GeneralHeaders.UserTBL.ID && e.FriendlyID == message.FriendlyID))
                //{
                //    outputPort.Handle(new GenericResponse<GetReservationResponse>(new GetReservationResponse
                //    {
                //        Message = "دسترسی ندارید",
                //        Status = 400
                //    }));
                //    return;
                //}
                var key = $"{message.GeneralHeaders.RequestedIP}###{message.GeneralHeaders.RequestedPage}###{message.GeneralHeaders.RequestedDevice}###{message.GeneralHeaders.Agent}";
                var room = _db.MeetingReservationTBLs.FirstOrDefault(e => e.IDRoomTBLPlanTBL == message.PlanID && (e.Explain == key || e.IDUserTBL == id));
                if (room == null)
                {
                    outputPort.Handle(new GenericResponse<GetReservationResponse>(new GetReservationResponse
                    {
                        Message = "",
                        Status = 404
                    }));
                    return;
                }



                outputPort.Handle(new GenericResponse<GetReservationResponse>(new GetReservationResponse
                {
                    Message = "fixed",
                    Status = 200,
                    Data = new MiniReservationJSON
                    {
                        ID = room.ID,
                        NickName = room.UserNickName
                    }
                }));

            }
            catch (Exception e)
            {
                Statics.Log("GetReservationUseCase", e.Message);
            }

        }
    }
    #endregion

    #region GetPollList
    public class GetPollListUseCase : IGetPollListUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IMemoryCache _memoryCache;
        private readonly IConfiguration _configuration;
        private readonly IMediator _mediator;
        public GetPollListUseCase(IDBContext repository,
            IConfiguration configuration,
            IMediator _mediator,
            IMemoryCache memoryCache)
        {
            _db = repository;
            _configuration = configuration;
            this._mediator = _mediator;
            _memoryCache = memoryCache;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(GetPollListRequest message,
            IOutPutPort<GenericResponse<GetPollListResponse>> outputPort)
        {
            try
            {
                // ساخت کلید کش بر اساس meetID و userID
                var init = await _commonMethods.Initialize<GetPollListRequest>(message);
                var user = init.Item1;
                var meet = init.Item2;

                if (user == null || meet == null)
                {
                    outputPort.Handle(new GenericResponse<GetPollListResponse>(new GetPollListResponse
                    {
                        Message = "دسترسی ندارید",
                        Status = 400
                    }));
                    return;
                }

                // ایجاد کلید کش یکتا
                string cacheKey = $"PollList_{meet.MeetID}";

                // تلاش برای دریافت از کش
                if (_memoryCache.TryGetValue(cacheKey, out List<PollJSON> cachedPolls))
                {
                    outputPort.Handle(new GenericResponse<GetPollListResponse>(new GetPollListResponse
                    {
                        Message = "ok (from cache)",
                        Status = 200,
                        Data = cachedPolls
                    }));
                    return;
                }

                // اگر در کش نبود، از دیتابیس بگیر
                var userMeet = _db.UserTBLToMeetingTBLs
                    .Include(e => e.UserTBLToMeetingTBLLogs)
                    .FirstOrDefault(e => e.MeetID == meet.MeetID && e.UUID == user.UUID);

                var q = _db.MeetPollQuizTBLs
                    .Where(e => (e.IsForAll || e.IDMeetingTBL == meet.ID) && e.Status == MainEntity_Status.LOG_NORMAL)
                    .Include(e => e.MeetPollQuizAnsTBLs)
                    .Select(e => new PollJSON
                    {
                        ID = e.ID,
                        Question = e.Question,
                        Type = e.Type,
                        Answers = e.MeetPollQuizAnsTBLs != null && e.MeetPollQuizAnsTBLs.Count > 0
                            ? e.MeetPollQuizAnsTBLs.OrderBy(r => r.Score).Select(r => new PoolAnsJSON
                            {
                                Content = r.Answer,
                                ID = r.ID
                            }).ToList()
                            : new List<PoolAnsJSON>(),
                    }).ToList();

                // ذخیره در کش با تنظیمات
                var cacheOptions = new MemoryCacheEntryOptions()
                    .SetSlidingExpiration(TimeSpan.FromMinutes(30)) // 30 دقیقه عدم استفاده، کش حذف شود
                    .SetAbsoluteExpiration(TimeSpan.FromHours(2))    // حداکثر 2 ساعت در کش بماند
                    .SetPriority(CacheItemPriority.Normal)          // اولویت عادی
                    .RegisterPostEvictionCallback((key, value, reason, state) =>
                    {
                        // لاگ در صورت نیاز
                        Console.WriteLine($"Cache removed: {key}, Reason: {reason}");
                    });

                _memoryCache.Set(cacheKey, q, cacheOptions);

                outputPort.Handle(new GenericResponse<GetPollListResponse>(new GetPollListResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = q
                }));
            }
            catch (Exception e)
            {
                Statics.Log("GetPollListUseCase", e);
                outputPort.Handle(new GenericResponse<GetPollListResponse>(new GetPollListResponse
                {
                    Message = "user not available",
                    Status = 400,
                    Data = new List<PollJSON>()
                }));
            }
        }
    }
    #endregion

    #region GetUnansweredPollList
    public class GetUnansweredPollListUseCase : IGetUnansweredPollListUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IMemoryCache _memoryCache;
        private readonly IConfiguration _configuration;
        private readonly IMediator _mediator;
        public GetUnansweredPollListUseCase(IDBContext repository,
            IConfiguration configuration,
            IMediator _mediator,
            IMemoryCache memoryCache)
        {
            _db = repository;
            _configuration = configuration;
            this._mediator = _mediator;
            _memoryCache = memoryCache;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(GetUnansweredPollListRequest message,
            IOutPutPort<GenericResponse<GetUnansweredPollListResponse>> outputPort)
        {
            try
            {
                var init = await _commonMethods.Initialize<GetUnansweredPollListRequest>(message);
                var user = init.Item1;
                var meet = init.Item2;

                if (user == null || meet == null)
                {
                    outputPort.Handle(new GenericResponse<GetUnansweredPollListResponse>(new GetUnansweredPollListResponse
                    {
                        Message = "دسترسی ندارید",
                        Status = 400,
                        Data = new List<PollJSON>()
                    }));
                    return;
                }

                // 1. Get all questions for this meeting
                var allPolls = await _db.MeetPollQuizTBLs
                    .Where(e => (e.IsForAll || e.IDMeetingTBL == meet.ID) && e.Status == MainEntity_Status.LOG_NORMAL)
                    .Include(e => e.MeetPollQuizAnsTBLs)
                    .ToListAsync();



                // 3. Collect answered question IDs
                var answeredQuestionIds = new HashSet<long>();

                if (_db.MeetPollQuizAnsTBLToUserMeetTBLs.Any(ans => ans.IDUserTBLToMeetingTBL.HasValue &&
                            ans.UserTBLToMeetingTBL.UserTBL.ID == user.ID &&
                            (ans.MeetPollQuizAnsTBL.QuizTBL.IDMeetingTBL == meet.ID || ans.MeetPollQuizAnsTBL.QuizTBL.IDMeetingTBL == null)))
                {
                    // A. Answers recorded in MeetPollQuizAnsTBLToUserMeetTBLs
                    var answeredFromDb = await _db.MeetPollQuizAnsTBLToUserMeetTBLs
                        .Where(ans => ans.IDUserTBLToMeetingTBL.HasValue &&
                            ans.UserTBLToMeetingTBL.UserTBL.ID == user.ID &&
                             ans.UserTBLToMeetingTBL.MeetID == meet.MeetID &&
                            (ans.MeetPollQuizAnsTBL.QuizTBL.IDMeetingTBL == meet.ID || ans.MeetPollQuizAnsTBL.QuizTBL.IDMeetingTBL == null)


                            )
                        .Select(ans => ans.MeetPollQuizAnsTBL.IDQuizTBL)
                        .Distinct()
                        .ToListAsync();

                    foreach (var qId in answeredFromDb)
                    {
                        answeredQuestionIds.Add(qId);
                    }

                    // B. Also check UserTBLToMeetingTBLLogs for POLL_ATTENDANCE_VERIFIED
                    var pollAttendanceLogs = await _db.UserTBLToMeetingTBLLogs
                        .Where(l => l.Key == "POLL_ATTENDANCE_VERIFIED" && !string.IsNullOrEmpty(l.Value) && l.UserTBLToMeetingTBL.UUID == user.UUID && l.UserTBLToMeetingTBL.MeetID == meet.MeetID)
                        .Select(l => l.Value)
                        .ToListAsync();

                    foreach (var log in pollAttendanceLogs)
                    {
                        var match = System.Text.RegularExpressions.Regex.Match(log, @"شناسه سوال:\s*(\d+)");
                        if (match.Success && long.TryParse(match.Groups[1].Value, out long qId))
                        {
                            answeredQuestionIds.Add(qId);
                        }
                    }
                }

                // 4. Return only questions not yet answered
                var unansweredPolls = allPolls
                    .Where(e => !answeredQuestionIds.Contains(e.ID))
                    .Select(e => new PollJSON
                    {
                        ID = e.ID,
                        Question = e.Question,
                        Type = e.Type,
                        Answers = e.MeetPollQuizAnsTBLs != null && e.MeetPollQuizAnsTBLs.Count > 0
                            ? e.MeetPollQuizAnsTBLs.OrderBy(r => r.Score).Select(r => new PoolAnsJSON
                            {
                                Content = r.Answer,
                                ID = r.ID
                            }).ToList()
                            : new List<PoolAnsJSON>(),
                    }).ToList();

                outputPort.Handle(new GenericResponse<GetUnansweredPollListResponse>(new GetUnansweredPollListResponse
                {
                    Message = "ok",
                    Status = 200,
                    Data = unansweredPolls
                }));
            }
            catch (Exception e)
            {
                Statics.Log("GetUnansweredPollListUseCase", e);
                outputPort.Handle(new GenericResponse<GetUnansweredPollListResponse>(new GetUnansweredPollListResponse
                {
                    Message = "error",
                    Status = 400,
                    Data = new List<PollJSON>()
                }));
            }
        }
    }
    #endregion

    #region AnswerPollList
    public class AnswerPollListUseCase : IAnswerPollListUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IMemoryCache _memoryCache;
        private readonly IConfiguration _configuration;
        private readonly IMediator _mediator;
        public AnswerPollListUseCase(IDBContext repository,
            IConfiguration configuration,
            IMediator _mediator,
            IMemoryCache memoryCache)
        {
            _db = repository;
            _configuration = configuration;
            this._mediator = _mediator;
            _memoryCache = memoryCache;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(AnswerPollListRequest message,
            IOutPutPort<GenericResponse<AnswerPollListResponse>> outputPort)
        {
            try
            {
                var init = await _commonMethods.Initialize<AnswerPollListRequest>(message);
                var user = init.Item1;
                var meet = init.Item2;


                if (init.Item1 == null || init.Item2 == null)
                {
                    outputPort.Handle(new GenericResponse<AnswerPollListResponse>(new AnswerPollListResponse
                    {
                        Message = "دسترسی ندارید",
                        Status = 400
                    }));
                    return;
                }
                var userMeet = _db.UserTBLToMeetingTBLs
                          .Include(e => e.UserTBLToMeetingTBLLogs)
                          .FirstOrDefault(e => e.MeetID == meet.MeetID && e.UUID == user.UUID);

                if (userMeet == null)
                {
                    userMeet = _db.UserTBLToMeetingTBLs
                        .FirstOrDefault(e => (e.MeetID == meet.MeetID || (e.MeetingTBL != null && e.MeetingTBL.MeetID == meet.MeetID)) &&
                            (
                                e.UUID == user.UUID ||
                                (user.ID > 0 && e.UserTBL != null && e.UserTBL.ID == user.ID) ||
                                (!string.IsNullOrEmpty(user.NationalCode) && e.NationalCode == user.NationalCode) ||
                                (!string.IsNullOrEmpty(user.PhoneNumber) && e.Phone == user.PhoneNumber)
                            )
                        );
                }

                if (userMeet != null && message.AnswerItemRequestJSONs != null)
                {
                    foreach (var i in message.AnswerItemRequestJSONs)
                    {
                        // Avoid duplicate answers
                        if (!_db.MeetPollQuizAnsTBLToUserMeetTBLs.Any(a => a.IDUserTBLToMeetingTBL == userMeet.ID && a.IDMeetPollQuizAnsTBL == i.ID))
                        {
                            _db.MeetPollQuizAnsTBLToUserMeetTBLs.Add(new MeetPollQuizAnsTBLToUserMeetTBL
                            {
                                Content = i.Content,
                                IDMeetPollQuizAnsTBL = i.ID,
                                IDUserTBLToMeetingTBL = userMeet.ID,
                                Type = MainEntity_Types.Normal,
                                Status = MainEntity_Status.Default,
                            });
                        }
                    }
                    _db.SaveChanges();
                }

                outputPort.Handle(new GenericResponse<AnswerPollListResponse>(new AnswerPollListResponse
                {
                    Message = "ok",
                    Status = 200,
                }));
            }
            catch (Exception e)
            {
                Statics.Log("AnswerPollListUseCase", e);
                outputPort.Handle(new GenericResponse<AnswerPollListResponse>(new AnswerPollListResponse
                {
                    Message = "ok",
                    Status = 200,
                }));
            }
        }
    }
    #endregion

    #region UpdatePresentMinToCertOfMeet
    public class UpdatePresentMinToCertOfMeetUseCase : IUpdatePresentMinToCertOfMeetUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private readonly IMemoryCache _memoryCache;
        private readonly IConfiguration _configuration;
        private readonly IMediator _mediator;
        public UpdatePresentMinToCertOfMeetUseCase(IDBContext repository,
            IConfiguration configuration,
            IMediator _mediator,
            IMemoryCache memoryCache)
        {
            _db = repository;
            _configuration = configuration;
            this._mediator = _mediator;
            _memoryCache = memoryCache;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(UpdatePresentMinToCertOfMeetRequest message,
            IOutPutPort<GenericResponse<UpdatePresentMinToCertOfMeetResponse>> outputPort)
        {
            try
            {
                var init = await _commonMethods.Initialize<UpdatePresentMinToCertOfMeetRequest>(message);
                var user = init.Item1;
                var meet = init.Item2;


                if (init.Item1 == null || init.Item2 == null)
                {
                    outputPort.Handle(new GenericResponse<UpdatePresentMinToCertOfMeetResponse>(new UpdatePresentMinToCertOfMeetResponse
                    {
                        Message = "دسترسی ندارید",
                        Status = 400
                    }));
                    return;
                }
                var userMeet = _db.UserTBLToMeetingTBLs
                          .Include(e => e.UserTBLToMeetingTBLLogs)
                          .FirstOrDefault(e => e.MeetID == meet.MeetID && e.UUID == user.UUID);
                if (!user.VerifyUserPermissions("edit_meeting") || userMeet == null )
                {
                    outputPort.Handle(new GenericResponse<UpdatePresentMinToCertOfMeetResponse>(new UpdatePresentMinToCertOfMeetResponse
                    {
                        Message = "forbidden",
                        Status = 403,
                    })); return;
                }
                meet.PresentMinutesToCert = message.Minutes;
                _db.Update(meet); _db.SaveChanges();

                outputPort.Handle(new GenericResponse<UpdatePresentMinToCertOfMeetResponse>(new UpdatePresentMinToCertOfMeetResponse
                {
                    Message = "ok",
                    Status = 200,
                }));
            }
            catch (Exception e)
            {
                Statics.Log("UpdatePresentMinToCertOfMeetUseCase", e);
                outputPort.Handle(new GenericResponse<UpdatePresentMinToCertOfMeetResponse>(new UpdatePresentMinToCertOfMeetResponse
                {
                    Message = "ok",
                    Status = 200,
                }));
            }
        }
    }
    #endregion

    #region GetRoomMetadataUseCase
    public class GetRoomMetadataUseCase : IGetRoomMetadataUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }

        public GetRoomMetadataUseCase(IDBContext repository, IConfiguration configuration, IWebHostEnvironment hosting)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(GetRoomMetadataRequest message, IOutPutPort<GenericResponse<GetRoomMetadataResponse>> outputPort)
        {
            try
            {
                var room = await _db.RoomTBLs.FirstOrDefaultAsync(r => r.FriendlyID == message.FriendlyID);
                if (room == null)
                {
                    outputPort.Handle(new GenericResponse<GetRoomMetadataResponse>(new GetRoomMetadataResponse { Message = "Room not found", Status = 404 }));
                    return;
                }

                var meta = await _db.RoomMetaTBLs.FirstOrDefaultAsync(m => m.IDRoomTBL == room.ID && m.Key == message.Key && m.Status == MainEntity_Status.Enabled);
                outputPort.Handle(new GenericResponse<GetRoomMetadataResponse>(new GetRoomMetadataResponse
                {
                    Message = "ok",
                    Status = 200,
                    Key = message.Key,
                    Value = meta?.Value,
                    DataType = meta?.DataType ?? MainEntity_Types.META_STRING
                }));
            }
            catch (Exception ex)
            {
                Statics.Log("GetRoomMetadataUseCase", ex);
                outputPort.Handle(new GenericResponse<GetRoomMetadataResponse>(new GetRoomMetadataResponse { Message = "error", Status = 500 }));
            }
        }
    }
    #endregion

    #region SetRoomMetadataUseCase
    public class SetRoomMetadataUseCase : ISetRoomMetadataUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }

        public SetRoomMetadataUseCase(IDBContext repository, IConfiguration configuration, IWebHostEnvironment hosting)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(SetRoomMetadataRequest message, IOutPutPort<GenericResponse<SetRoomMetadataResponse>> outputPort)
        {
            try
            {
                var room = await _db.RoomTBLs.FirstOrDefaultAsync(r => r.FriendlyID == message.FriendlyID);
                if (room == null)
                {
                    outputPort.Handle(new GenericResponse<SetRoomMetadataResponse>(new SetRoomMetadataResponse { Message = "Room not found", Status = 404 }));
                    return;
                }

                var reqUser = message.GeneralHeaders.UserTBL;
                bool isSuperAdmin = reqUser != null && (
                    reqUser.Type == MainEntity_Types.USER_ADMINSTRATOR ||
                    (reqUser.Username != null && reqUser.Username.Equals("mohrez", StringComparison.OrdinalIgnoreCase)) ||
                    reqUser.VerifyUserPermissions("manage_admins")
                );
                bool isOwner = reqUser != null && room.IDOwnerTBL == reqUser.ID;
                bool isRoomAdmin = reqUser != null && await _db.RoomTBLToUserTBLs.AnyAsync(ru => ru.FriendlyIDRoomTBL == room.FriendlyID && ru.UUIDParticipatorTBL == reqUser.UUID && ru.Type == (MainEntity_Types)551);

                if (!isSuperAdmin && !isOwner && !isRoomAdmin)
                {
                    outputPort.Handle(new GenericResponse<SetRoomMetadataResponse>(new SetRoomMetadataResponse { Message = "Forbidden", Status = 403 }));
                    return;
                }

                await _commonMethods.SetRoomMetadataAsync(room.ID, message.Key, message.Value, message.DataType);

                outputPort.Handle(new GenericResponse<SetRoomMetadataResponse>(new SetRoomMetadataResponse
                {
                    Message = "ok",
                    Status = 200,
                    Success = true
                }));
            }
            catch (Exception ex)
            {
                Statics.Log("SetRoomMetadataUseCase", ex);
                outputPort.Handle(new GenericResponse<SetRoomMetadataResponse>(new SetRoomMetadataResponse { Message = "error", Status = 500 }));
            }
        }
    }
    #endregion

    #region GetRoomFullDetailsUseCase
    public class GetRoomFullDetailsUseCase : IGetRoomFullDetailsUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }

        public GetRoomFullDetailsUseCase(IDBContext repository, IConfiguration configuration, IWebHostEnvironment hosting)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(GetRoomFullDetailsRequest message, IOutPutPort<GenericResponse<GetRoomFullDetailsResponse>> outputPort)
        {
            try
            {
                var room = await _db.RoomTBLs
                    .Include(r => r.RoomTBLToUserTBLs)
                    .ThenInclude(ru => ru.ParticipatorTBL)
                    .Include(r => r.RoomMetaTBLs)
                    .FirstOrDefaultAsync(r => r.FriendlyID == message.FriendlyID && r.Status != MainEntity_Status.Delete);

                if (room == null)
                {
                    outputPort.Handle(new GenericResponse<GetRoomFullDetailsResponse>(new GetRoomFullDetailsResponse { Message = "Room not found", Status = 404 }));
                    return;
                }

                var reqUser = message.GeneralHeaders.UserTBL;
                bool isSuperAdmin = reqUser != null && (
                    reqUser.Type == MainEntity_Types.USER_ADMINSTRATOR ||
                    (reqUser.Username != null && reqUser.Username.Equals("mohrez", StringComparison.OrdinalIgnoreCase)) ||
                    reqUser.VerifyUserPermissions("manage_admins")
                );
                bool isOwner = reqUser != null && room.IDOwnerTBL == reqUser.ID;
                bool isRoomAdmin = reqUser != null && room.RoomTBLToUserTBLs != null && room.RoomTBLToUserTBLs.Any(ru => ru.UUIDParticipatorTBL == reqUser.UUID && ru.Type == (MainEntity_Types)551);

                string? coverImage = room.RoomMetaTBLs?.FirstOrDefault(m => m.Key == "image_cover" && m.Status == MainEntity_Status.Enabled)?.Value;

                var members = room.RoomTBLToUserTBLs?.Select(ru => new RoomUserMemberDTO
                {
                    ID = ru.ID,
                    UUID = ru.UUIDParticipatorTBL,
                    Fullname = ru.ParticipatorTBL?.GetName() ?? ru.UUIDParticipatorTBL,
                    Username = ru.ParticipatorTBL?.Username ?? "",
                    Type = ru.Type,
                    Status = (int)ru.Status
                }).ToList() ?? new List<RoomUserMemberDTO>();

                var metadataDict = room.RoomMetaTBLs?
                    .Where(m => m.Status == MainEntity_Status.Enabled)
                    .ToDictionary(m => m.Key, m => m.Value) ?? new Dictionary<string, string?>();

                outputPort.Handle(new GenericResponse<GetRoomFullDetailsResponse>(new GetRoomFullDetailsResponse
                {
                    Message = "ok",
                    Status = 200,
                    FriendlyID = room.FriendlyID,
                    Title = room.Title,
                    Explain = room.Explain,
                    Bio = room.Bio,
                    TTR_URL = room.TTR_URL,
                    Avatar = room.Avatar,
                    Logo = room.Logo,
                    PresentationPath = room.PresentationPath,
                    CoverImage = coverImage,
                    NajmID = room.NajmID,
                    RequiredAdminAcceptToView = room.RequiredAdminAcceptToView,
                    RequiredLoginToView = room.RequiredLoginToView,
                    RecordRoom = room.RecordRoom,
                    IsPublicRoom = room.IsPublicRoom,
                    IsSuperPrivateRoom = room.IsSuperPrivateRoom,
                    IsPrivateRoom = room.IsPrivateRoom,
                    IsSubscribed = room.IsSubscribed,
                    IsShowMemberVIPBeforeEndTheMeeting = room.IsShowMemberVIPBeforeEndTheMeeting,
                    OwnerID = room.IDOwnerTBL,
                    IsOwner = isOwner || isSuperAdmin,
                    IsRoomAdmin = isRoomAdmin,
                    CanEdit = isOwner || isSuperAdmin,
                    Members = members,
                    Metadatas = metadataDict
                }));
            }
            catch (Exception ex)
            {
                Statics.Log("GetRoomFullDetailsUseCase", ex);
                outputPort.Handle(new GenericResponse<GetRoomFullDetailsResponse>(new GetRoomFullDetailsResponse { Message = "error", Status = 500 }));
            }
        }
    }
    #endregion

    #region EditRoomFullUseCase
    public class EditRoomFullUseCase : IEditRoomFullUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }

        public EditRoomFullUseCase(IDBContext repository, IConfiguration configuration, IWebHostEnvironment hosting)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(EditRoomFullRequest message, IOutPutPort<GenericResponse<EditRoomFullResponse>> outputPort)
        {
            try
            {
                var room = await _db.RoomTBLs
                    .Include(r => r.RoomTBLToUserTBLs)
                    .FirstOrDefaultAsync(r => r.FriendlyID == message.FriendlyID);

                if (room == null)
                {
                    outputPort.Handle(new GenericResponse<EditRoomFullResponse>(new EditRoomFullResponse { Message = "Room not found", Status = 404 }));
                    return;
                }

                var reqUser = message.GeneralHeaders.UserTBL;
                bool isSuperAdmin = reqUser != null && (
                    reqUser.Type == MainEntity_Types.USER_ADMINSTRATOR ||
                    (reqUser.Username != null && reqUser.Username.Equals("mohrez", StringComparison.OrdinalIgnoreCase)) ||
                    reqUser.VerifyUserPermissions("manage_admins")
                );
                bool isOwner = reqUser != null && room.IDOwnerTBL == reqUser.ID;

                // Only owner or super admin can save updates; ROOMTOUSER_ADMIN (type 551) can view but cannot edit
                if (!isOwner && !isSuperAdmin)
                {
                    outputPort.Handle(new GenericResponse<EditRoomFullResponse>(new EditRoomFullResponse { Message = "Only room owner can modify room settings", Status = 403 }));
                    return;
                }

                if (!string.IsNullOrWhiteSpace(message.Title))
                {
                    room.Title = message.Title;
                }

                room.Explain = message.Explain;
                room.Bio = message.Bio;
                room.TTR_URL = message.TTR_URL;
                if (!string.IsNullOrEmpty(message.Avatar)) room.Avatar = message.Avatar;
                if (!string.IsNullOrEmpty(message.Logo)) room.Logo = message.Logo;
                if (!string.IsNullOrEmpty(message.PresentationPath)) room.PresentationPath = message.PresentationPath;

                room.RequiredAdminAcceptToView = message.RequiredAdminAcceptToView;
                room.RequiredLoginToView = message.RequiredLoginToView;
                room.RecordRoom = message.RecordRoom;
                room.IsSuperPrivateRoom = message.IsSuperPrivateRoom;
                room.IsPrivateRoom = message.IsPrivateRoom;
                room.IsSubscribed = message.IsSubscribed;
                room.IsShowMemberVIPBeforeEndTheMeeting = message.IsShowMemberVIPBeforeEndTheMeeting;
                room.UpdatedAt = DateTime.UtcNow;

                _db.RoomTBLs.Update(room);

                // Update Cover Image metadata if provided
                if (message.CoverImage != null)
                {
                    await _commonMethods.SetRoomMetadataAsync(room.ID, "image_cover", message.CoverImage, MainEntity_Types.META_STRING);
                }

                // Handle Add / Remove Admins (ROOMTOUSER_ADMIN = 551)
                if (message.AddAdminUUIDs != null && message.AddAdminUUIDs.Any())
                {
                    foreach (var uuid in message.AddAdminUUIDs)
                    {
                        var userObj = await _db.UserTBLs.FirstOrDefaultAsync(u => u.UUID == uuid || u.Username == uuid || u.PhoneNumber == uuid);
                        if (userObj != null)
                        {
                            var existingRu = await _db.RoomTBLToUserTBLs.FirstOrDefaultAsync(ru => ru.FriendlyIDRoomTBL == room.FriendlyID && ru.UUIDParticipatorTBL == userObj.UUID);
                            if (existingRu == null)
                            {
                                _db.RoomTBLToUserTBLs.Add(new RoomTBLToUserTBL
                                {
                                    FriendlyID = Guid.NewGuid().ToString("N"),
                                    FriendlyIDRoomTBL = room.FriendlyID,
                                    UUIDParticipatorTBL = userObj.UUID,
                                    Type = (MainEntity_Types)551, // ROOMTOUSER_ADMIN
                                    Status = MainEntity_Status.Enabled,
                                    DateInsert = DateTime.UtcNow
                                });
                            }
                            else
                            {
                                existingRu.Type = (MainEntity_Types)551;
                                _db.RoomTBLToUserTBLs.Update(existingRu);
                            }
                        }
                    }
                }

                if (message.RemoveAdminUUIDs != null && message.RemoveAdminUUIDs.Any())
                {
                    foreach (var uuid in message.RemoveAdminUUIDs)
                    {
                        var existingRu = await _db.RoomTBLToUserTBLs.FirstOrDefaultAsync(ru => ru.FriendlyIDRoomTBL == room.FriendlyID && ru.UUIDParticipatorTBL == uuid && ru.Type == (MainEntity_Types)551);
                        if (existingRu != null)
                        {
                            _db.RoomTBLToUserTBLs.Remove(existingRu);
                        }
                    }
                }

                await _db.SaveChangesAsync();

                outputPort.Handle(new GenericResponse<EditRoomFullResponse>(new EditRoomFullResponse
                {
                    Message = "ok",
                    Status = 200
                }));
            }
            catch (Exception ex)
            {
                Statics.Log("EditRoomFullUseCase", ex);
                outputPort.Handle(new GenericResponse<EditRoomFullResponse>(new EditRoomFullResponse { Message = "error", Status = 500 }));
            }
        }
    }
    #endregion

    #region SendOTPRoomSubscribedRegistration
    public class SendOTPRoomSubscribedRegistrationUseCase : ISendOTPRoomSubscribedRegistrationUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        private ISendSMS sms { get; }
        
        public SendOTPRoomSubscribedRegistrationUseCase(IDBContext repository,
            IConfiguration configuration,
            ISendSMS sms)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
            this.sms = sms;
        }

        public async Task handleAsync(SendOTPRoomSubscribedRegistrationRequest message,
            IOutPutPort<GenericResponse<SendOTPRoomSubscribedRegistrationResponse>> outputPort)
        {
            if (string.IsNullOrWhiteSpace(message.NationalCode) || string.IsNullOrWhiteSpace(message.Phone))
            {
                outputPort.Handle(new GenericResponse<SendOTPRoomSubscribedRegistrationResponse>(new SendOTPRoomSubscribedRegistrationResponse
                {
                    Message = "لطفاً کد ملی و شماره همراه خود را وارد نمایید",
                    Status = 400,
                }));
                return;
            }

            var nationalCode = message.NationalCode.Trim();
            var phone = message.Phone.Trim();
            
            var validator = PhoneValidator.Verify(phone);
            if (!validator.IsValid)
            {
                outputPort.Handle(new GenericResponse<SendOTPRoomSubscribedRegistrationResponse>(new SendOTPRoomSubscribedRegistrationResponse
                {
                    Message = "شماره همراه وارد شده نامعتبر است",
                    Status = 400,
                }));
                return;
            }
            
            var user = await _db.UserTBLs.FirstOrDefaultAsync(e => e.PhoneNumber == validator.NormalizedPhoneNumber || e.NationalCode == nationalCode);
            if (user == null)
            {
                user = new UserTBL
                {
                    UUID = Guid.NewGuid().ToString(),
                    PhoneNumber = validator.NormalizedPhoneNumber,
                    NationalCode = nationalCode,
                    DateInsert = DateTime.UtcNow,
                    Status = MainEntity_Status.IsWaiting,
                    Type = MainEntity_Types.Normal
                };
                _db.UserTBLs.Add(user);
                await _db.SaveChangesAsync();
            }
            else
            {
                // Ensure Phone and NationalCode are up-to-date for this user
                if (string.IsNullOrWhiteSpace(user.NationalCode) || string.IsNullOrWhiteSpace(user.PhoneNumber))
                {
                    user.NationalCode = nationalCode;
                    user.PhoneNumber = validator.NormalizedPhoneNumber;
                    _db.Update(user);
                    await _db.SaveChangesAsync();
                }
            }

            if (_db.UserTBLLogs.Count(e => e.Key == UserTBLLogs.KEY_SMS && e.IDUser == user.ID && e.DateInsert.AddHours(5) > DateTime.UtcNow) > 5)
            {
                outputPort.Handle(new GenericResponse<SendOTPRoomSubscribedRegistrationResponse>(new SendOTPRoomSubscribedRegistrationResponse
                {
                    Message = "تعداد درخواست پیامک بیش از حد مجاز بود. لطفاً کمی بعد تلاش کنید",
                    Status = 403,
                }));
                return;
            }

            int code = new Random().Next(1000, 9999);
            byte[] otph, otps;
            _commonMethods.CreatePasswordHash(code.ToString(), out otph, out otps);
            user.OTPHash = otph;
            user.OTPSalt = otps;
            user.AddIP(message.GeneralHeaders.RequestedIP);
            
            var g = Guid.NewGuid();
            while (_db.UserTBLs.Any(r => r.AllowedGUID.Any(e => e == g)))
            {
                g = Guid.NewGuid();
            }
            user.AddGuid(g);
            _db.Update(user);
            
            _db.UserTBLLogs.Add(new UserTBLLogs
            {
                Key = UserTBLLogs.KEY_SMS,
                Value = "",
                IDUser = user.ID,
                DateInsert = DateTime.UtcNow,
            });
            
            string guid = Guid.NewGuid().ToString();
            _db.UserTBLLogs.Add(new UserTBLLogs
            {
                Key = UserTBLLogs.KEY_CODE,
                Value = guid.ToString(),
                IDUser = user.ID,
                Explain = code.ToString(),
                DateInsert = DateTime.UtcNow,
            });
            
            user.OTPExpire = DateTime.UtcNow.AddHours(1);
            await _db.SaveChangesAsync();

            await sms.SendOTP(validator.NormalizedPhoneNumber, code);

            string rawNumber = validator.NormalizedPhoneNumber;
            string maskedNumber = rawNumber.Length >= 10
                ? (rawNumber.StartsWith("0") ? rawNumber.Substring(0, 4) + "*****" + rawNumber.Substring(rawNumber.Length - 2) : "0" + rawNumber.Substring(0, 3) + "*****" + rawNumber.Substring(rawNumber.Length - 2))
                : rawNumber;

            outputPort.Handle(new GenericResponse<SendOTPRoomSubscribedRegistrationResponse>(new SendOTPRoomSubscribedRegistrationResponse
            {
                Message = "ok",
                Status = 200,
                Guid = guid,
                MaskedPhone = maskedNumber,
                Phone = validator.NormalizedPhoneNumber
            }));
        }
    }
    #endregion
    
    #region ConfirmOTPRoomSubscribedRegistration
    public class ConfirmOTPRoomSubscribedRegistrationUseCase : IConfirmOTPRoomSubscribedRegistrationUseCase
    {
        public IDBContext _db { get; }
        public CommonMethods _commonMethods { get; }
        private IWebHostEnvironment hosting;
        
        public ConfirmOTPRoomSubscribedRegistrationUseCase(IDBContext repository,
            IConfiguration configuration)
        {
            _db = repository;
            _commonMethods = new CommonMethods(configuration, repository, hosting);
        }

        public async Task handleAsync(ConfirmOTPRoomSubscribedRegistrationRequest message,
            IOutPutPort<GenericResponse<ConfirmOTPRoomSubscribedRegistrationResponse>> outputPort)
        {
            if (string.IsNullOrWhiteSpace(message.Code) || string.IsNullOrWhiteSpace(message.Guid))
            {
                outputPort.Handle(new GenericResponse<ConfirmOTPRoomSubscribedRegistrationResponse>(new ConfirmOTPRoomSubscribedRegistrationResponse
                {
                    Message = "اطلاعات ارسالی ناقص است",
                    Status = 400,
                }));
                return;
            }

            var log = await _db.UserTBLLogs.FirstOrDefaultAsync(e => e.Value == message.Guid && e.Key == UserTBLLogs.KEY_CODE);
            if (log == null)
            {
                outputPort.Handle(new GenericResponse<ConfirmOTPRoomSubscribedRegistrationResponse>(new ConfirmOTPRoomSubscribedRegistrationResponse
                {
                    Message = "درخواست نامعتبر است",
                    Status = 404,
                }));
                return;
            }

            var user = await _db.UserTBLs.FirstOrDefaultAsync(e => e.ID == log.IDUser);
            if (user == null || user.OTPExpire == null || user.OTPExpire < DateTime.UtcNow)
            {
                outputPort.Handle(new GenericResponse<ConfirmOTPRoomSubscribedRegistrationResponse>(new ConfirmOTPRoomSubscribedRegistrationResponse
                {
                    Message = "کد شما منقضی شده است",
                    Status = 403,
                }));
                return;
            }

            string token = "";
            var verify = _commonMethods.VerifyPasswordHash(message.Code, user.OTPHash, user.OTPSalt);
            if (verify)
            {
                // Update User Info
                if (!string.IsNullOrWhiteSpace(message.Firstname)) user.Firstname = message.Firstname.Trim();
                if (!string.IsNullOrWhiteSpace(message.Lastname)) user.LastName = message.Lastname.Trim();
                if (user.Status == MainEntity_Status.IsWaiting) user.Status = MainEntity_Status.Default; 

                // Assign to Room with IsWaiting status
                var room = await _db.RoomTBLs.FirstOrDefaultAsync(r => r.FriendlyID == message.RoomId);
                if (room != null)
                {
                    var existingLink = await _db.RoomTBLToUserTBLs.FirstOrDefaultAsync(r => r.FriendlyIDRoomTBL == room.FriendlyID && r.UUIDParticipatorTBL == user.UUID);
                    if (existingLink == null)
                    {
                        var newLink = new RoomTBLToUserTBL
                        {
                            FriendlyID = Guid.NewGuid().ToString(),
                            Status = MainEntity_Status.IsWaiting,
                            Type = MainEntity_Types.ROOMTOUSER_SUBSCRIBER,
                            DateInsert = DateTime.UtcNow,
                            ParticipatorTBL = user,
                            UUIDParticipatorTBL = user.UUID,
                            RoomTBL = room,
                            FriendlyIDRoomTBL = room.FriendlyID,
                            Explain = !string.IsNullOrWhiteSpace(message.ReceiptUrl) ? "{\"ReceiptUrl\":\"" + message.ReceiptUrl + "\"}" : null
                        };
                        _db.RoomTBLToUserTBLs.Add(newLink);
                    }
                }

                token = Statics.GenerateJWTLoginVC2(user, message.GeneralHeaders);
                user.OTPSalt = Array.Empty<byte>();
                user.OTPHash = Array.Empty<byte>();
                user.OTPExpire = DateTime.MinValue;
                _db.Update(user);
                await _db.SaveChangesAsync();
            }

            outputPort.Handle(new GenericResponse<ConfirmOTPRoomSubscribedRegistrationResponse>(new ConfirmOTPRoomSubscribedRegistrationResponse
            {
                Message = verify ? "ok" : "کد وارد شده نادرست میباشد!",
                Status = verify ? 200 : 403,
                Token = token,
                Fullname = verify ? user.GetName() : null,
            }));
        }
    }
    #endregion

    #region GetRoomWaitingMembersUseCase
    public class GetRoomWaitingMembersUseCase : IGetRoomWaitingMembersUseCase
    {
        public IDBContext _db { get; }
        public GetRoomWaitingMembersUseCase(IDBContext repository)
        {
            _db = repository;
        }

        public async Task handleAsync(GetRoomWaitingMembersRequest message, IOutPutPort<GenericResponse<GetRoomWaitingMembersResponse>> outputPort)
        {
            try
            {
                var room = await _db.RoomTBLs.FirstOrDefaultAsync(r => r.FriendlyID == message.RoomId);
                if (room == null)
                {
                    outputPort.Handle(new GenericResponse<GetRoomWaitingMembersResponse>(new GetRoomWaitingMembersResponse { Message = "Room not found", Status = 404 }));
                    return;
                }
                
                var members = await _db.RoomTBLToUserTBLs
                    .Where(r => r.FriendlyIDRoomTBL == message.RoomId && (r.Status == MainEntity_Status.IsWaiting || r.Status == MainEntity_Status.Deactive))
                    .Include(r => r.ParticipatorTBL)
                    .Select(r => new WaitingMemberJSON
                    {
                        UserId = r.ParticipatorTBL.ID,
                        Fullname = r.ParticipatorTBL.GetName(),
                        NationalCode = r.ParticipatorTBL.NationalCode,
                        Phone = r.ParticipatorTBL.PhoneNumber,
                        Status = (int)r.Status,
                        Explain = r.Explain
                    })
                    .ToListAsync();

                outputPort.Handle(new GenericResponse<GetRoomWaitingMembersResponse>(new GetRoomWaitingMembersResponse
                {
                    Message = "ok",
                    Status = 200,
                    Members = members
                }));
            }
            catch (Exception ex)
            {
                Statics.Log("GetRoomWaitingMembersUseCase", ex);
                outputPort.Handle(new GenericResponse<GetRoomWaitingMembersResponse>(new GetRoomWaitingMembersResponse { Message = "error", Status = 500 }));
            }
        }
    }
    #endregion

    #region ChangeRoomMemberStatusUseCase
    public class ChangeRoomMemberStatusUseCase : IChangeRoomMemberStatusUseCase
    {
        public IDBContext _db { get; }
        public ChangeRoomMemberStatusUseCase(IDBContext repository)
        {
            _db = repository;
        }

        public async Task handleAsync(ChangeRoomMemberStatusRequest message, IOutPutPort<GenericResponse<ChangeRoomMemberStatusResponse>> outputPort)
        {
            try
            {
                var roomLink = await _db.RoomTBLToUserTBLs
                    .FirstOrDefaultAsync(r => r.FriendlyIDRoomTBL == message.RoomId && r.ParticipatorTBL.ID == message.UserId);
                if (roomLink == null)
                {
                    outputPort.Handle(new GenericResponse<ChangeRoomMemberStatusResponse>(new ChangeRoomMemberStatusResponse { Message = "Member not found", Status = 404 }));
                    return;
                }
                
                roomLink.Status = (MainEntity_Status)message.Status;
                
                if (roomLink.Status == MainEntity_Status.Succedd || roomLink.Status == MainEntity_Status.Enabled)
                {
                    roomLink.Type = MainEntity_Types.ROOMTOUSER_SUBSCRIBER;
                    roomLink.Status = MainEntity_Status.Succedd;
                }

                _db.Update(roomLink);
                await _db.SaveChangesAsync();

                outputPort.Handle(new GenericResponse<ChangeRoomMemberStatusResponse>(new ChangeRoomMemberStatusResponse
                {
                    Message = "ok",
                    Status = 200,
                    Success = true
                }));
            }
            catch (Exception ex)
            {
                Statics.Log("ChangeRoomMemberStatusUseCase", ex);
                outputPort.Handle(new GenericResponse<ChangeRoomMemberStatusResponse>(new ChangeRoomMemberStatusResponse { Message = "error", Status = 500 }));
            }
        }
    }
    #endregion

    #region DirectRoomSubscribedRegistrationUseCase
    public class DirectRoomSubscribedRegistrationUseCase : IDirectRoomSubscribedRegistrationUseCase
    {
        public IDBContext _db { get; }
        public DirectRoomSubscribedRegistrationUseCase(IDBContext repository)
        {
            _db = repository;
        }

        public async Task handleAsync(DirectRoomSubscribedRegistrationRequest message, IOutPutPort<GenericResponse<DirectRoomSubscribedRegistrationResponse>> outputPort)
        {
            try
            {
                if (message.GeneralHeaders.UserTBL == null)
                {
                    outputPort.Handle(new GenericResponse<DirectRoomSubscribedRegistrationResponse>(new DirectRoomSubscribedRegistrationResponse { Message = "Unauthorized", Status = 401 }));
                    return;
                }

                var room = await _db.RoomTBLs.FirstOrDefaultAsync(r => r.FriendlyID == message.RoomId);
                if (room == null)
                {
                    outputPort.Handle(new GenericResponse<DirectRoomSubscribedRegistrationResponse>(new DirectRoomSubscribedRegistrationResponse { Message = "Room not found", Status = 404 }));
                    return;
                }

                var userObj = message.GeneralHeaders.UserTBL;
                
                var existingRu = await _db.RoomTBLToUserTBLs.FirstOrDefaultAsync(ru => ru.FriendlyIDRoomTBL == room.FriendlyID && ru.UUIDParticipatorTBL == userObj.UUID);
                if (existingRu == null)
                {
                    // Track user to prevent identity insert error
                    var trackedUser = await _db.UserTBLs.FirstOrDefaultAsync(u => u.UUID == userObj.UUID);
                    
                    _db.RoomTBLToUserTBLs.Add(new RoomTBLToUserTBL
                    {
                        FriendlyID = Guid.NewGuid().ToString(),
                        FriendlyIDRoomTBL = room.FriendlyID,
                        RoomTBL = room,
                        UUIDParticipatorTBL = userObj.UUID,
                        ParticipatorTBL = trackedUser,
                        DateInsert = DateTime.Now,
                        Status = MainEntity_Status.IsWaiting,
                        Type = MainEntity_Types.ROOMTOUSER_SUBSCRIBER,
                        Explain = !string.IsNullOrWhiteSpace(message.ReceiptUrl) ? "{\"ReceiptUrl\":\"" + message.ReceiptUrl + "\"}" : null
                    });
                    await _db.SaveChangesAsync();
                }
                else
                {
                    // If they already exist but was maybe rejected or waiting, update receipt?
                    if (existingRu.Status != MainEntity_Status.Succedd && existingRu.Status != MainEntity_Status.Enabled)
                    {
                        existingRu.Status = MainEntity_Status.IsWaiting;
                        existingRu.Explain = !string.IsNullOrWhiteSpace(message.ReceiptUrl) ? "{\"ReceiptUrl\":\"" + message.ReceiptUrl + "\"}" : existingRu.Explain;
                        _db.Update(existingRu);
                        await _db.SaveChangesAsync();
                    }
                }

                outputPort.Handle(new GenericResponse<DirectRoomSubscribedRegistrationResponse>(new DirectRoomSubscribedRegistrationResponse
                {
                    Message = "ok",
                    Status = 200
                }));
            }
            catch (Exception ex)
            {
                Statics.Log("DirectRoomSubscribedRegistrationUseCase", ex);
                outputPort.Handle(new GenericResponse<DirectRoomSubscribedRegistrationResponse>(new DirectRoomSubscribedRegistrationResponse { Message = "error", Status = 500 }));
            }
        }
    }
    #endregion
}