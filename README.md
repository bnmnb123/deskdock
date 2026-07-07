# DeskDock

DeskDock là một ứng dụng **Launcher bong bóng nổi** (floating widget launcher) đa năng, gọn nhẹ và cực kỳ thẩm mỹ được thiết kế riêng cho hệ điều hành Windows. Dự án được xây dựng bằng **C# & WPF (.NET 10.0)**.

<p align="center">
  <img src="Resources/deskdock_logo.png" width="128" height="128" alt="DeskDock Logo" />
</p>

## ✨ Tính năng chính

- **🎨 Thiết kế Glassmorphism hiện đại**: Giao diện kính mờ (acrylic) cao cấp. Hỗ trợ tùy biến màu Accent và mức độ trong suốt phù hợp với mọi hình nền desktop.
- **🫧 Bong bóng nổi thông minh (Floating Bubble)**: Thu gọn ứng dụng về góc màn hình dưới dạng bong bóng nổi, có thể kéo thả di chuyển tùy ý. Hỗ trợ hình nền bong bóng là ảnh tĩnh hoặc ảnh GIF động.
- **📁 Quản lý tệp tin & Kéo thả linh hoạt**: 
  - Kéo thả trực tiếp ứng dụng (.exe), thư mục, liên kết trang web vào thanh Dock.
  - Tạo thư mục ảo và phân cấp thư mục con không giới hạn (tối đa 10 cấp độ).
  - Tự động đồng bộ hóa cấu trúc thư mục thực khi kéo thả vào Dock.
- **🏷️ Hệ thống Tag & Tìm kiếm**: Phân loại các tệp tin theo thẻ tag tự đặt và tìm kiếm đệ quy nhanh chóng toàn bộ cơ sở dữ liệu.
- **✨ Biểu tượng siêu sạch (Clean Icons)**: Icon được lấy trực tiếp từ tệp tin gốc, loại bỏ hoàn toàn biểu tượng mũi tên shortcut (`.lnk`) để tối ưu hóa tính thẩm mỹ.
- **📝 Ghi chú nhanh (Quick Note)**: Tích hợp sẵn tab ghi chú để sao lưu nhanh các văn bản nháp.

## 🛠️ Yêu cầu hệ thống & Cài đặt

- Hệ điều hành: Windows 10 / Windows 11
- Môi trường chạy: **.NET Runtime 10.0** trở lên
- Build bằng Visual Studio hoặc qua .NET CLI:
  ```bash
  dotnet build -c Release
  ```

## ⚙️ Đóng góp & Bản quyền

Dự án này là mã nguồn mở và phi lợi nhuận. Mọi ý kiến đóng góp, báo lỗi (Issue) hoặc Pull Request đều được chào đón nồng nhiệt!
