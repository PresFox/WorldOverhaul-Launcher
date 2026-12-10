#include "surface_sheet_image.h"
#include "capture_png.h"
#include "frame_stream.h"
#include "sheet_detail_facts.h"
#include "surface_sheet_capture.h"
#include "surface_sheet_texture.h"

#include <windows.h>
#include <objbase.h>
#include <wincodec.h>
#include <wrl/client.h>
#include <d3d11.h>
#include <algorithm>
#include <array>
#include <bitset>
#include <cmath>
#include <cstdint>
#include <limits>
#include <stdexcept>
#include <system_error>
#include <vector>

namespace native_viewer {
namespace {
using Microsoft::WRL::ComPtr;
constexpr unsigned columns = 3, render_rows = 4, rows = 1 + render_rows;
constexpr unsigned margin = 24, gutter = 16, header = 72, caption = 42;
constexpr std::uint32_t background = 0xff1c2024;

void check_hr(HRESULT result, const char* operation) {
    if (FAILED(result)) throw std::system_error(static_cast<int>(result), std::system_category(), operation);
}

struct Font {
    HFONT handle;
    Font(int height, int weight)
        : handle(CreateFontW(-height, 0, 0, 0, weight, FALSE, FALSE, FALSE, DEFAULT_CHARSET,
                             OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY,
                             DEFAULT_PITCH | FF_DONTCARE, L"Segoe UI")) {
        if (!handle) throw std::runtime_error("Cannot create the surface sheet font");
    }
    ~Font() { DeleteObject(handle); }
};

struct Canvas {
    HDC dc{};
    HBITMAP bitmap{};
    HGDIOBJ previous{};
    std::uint32_t* pixels{};

    Canvas() = default;
    Canvas(const Canvas&) = delete;
    Canvas& operator=(const Canvas&) = delete;

    void create(unsigned width, unsigned height) {
        if (!height || !width || std::uint64_t(width) * height * 4 > std::numeric_limits<UINT>::max())
            throw std::length_error("Surface sheet exceeds the WIC bitmap buffer limit");
        dc = CreateCompatibleDC(nullptr);
        if (!dc) throw std::runtime_error("Cannot create the surface sheet drawing context");
        BITMAPINFO info{};
        info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = static_cast<LONG>(width);
        info.bmiHeader.biHeight = -static_cast<LONG>(height);
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        info.bmiHeader.biCompression = BI_RGB;
        void* bits{};
        bitmap = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &bits, nullptr, 0);
        if (!bitmap) throw std::runtime_error("Cannot allocate the surface sheet pixels");
        previous = SelectObject(dc, bitmap);
        if (!previous) throw std::runtime_error("Cannot select the surface sheet bitmap");
        pixels = static_cast<std::uint32_t*>(bits);
        std::fill_n(pixels, size_t(width) * height, background);
        SetBkMode(dc, TRANSPARENT);
    }

    void extend_width(unsigned old_width, unsigned new_width, unsigned height) {
        Canvas expanded;
        expanded.create(new_width,height);
        GdiFlush();
        for (unsigned y=0; y<height; ++y)
            std::copy_n(pixels+size_t(y)*old_width,old_width,expanded.pixels+size_t(y)*new_width);
        std::swap(dc,expanded.dc);
        std::swap(bitmap,expanded.bitmap);
        std::swap(previous,expanded.previous);
        std::swap(pixels,expanded.pixels);
    }

    LONG text_width(std::wstring_view value, const Font& font) const {
        const auto old_font = SelectObject(dc, font.handle);
        SIZE extent{};
        const BOOL ok = GetTextExtentPoint32W(dc, value.data(), static_cast<int>(value.size()), &extent);
        SelectObject(dc, old_font);
        if (!ok) throw std::runtime_error("Cannot measure the surface sheet text");
        return extent.cx;
    }

    void label(std::wstring_view value, RECT box, const Font& font, COLORREF color, UINT align) {
        if (value.empty()) return;
        HGDIOBJ old = SelectObject(dc, font.handle);
        SetTextColor(dc, color);
        const int height = DrawTextW(dc, value.data(), static_cast<int>(value.size()), &box,
                                     DT_SINGLELINE | DT_VCENTER | DT_END_ELLIPSIS | DT_NOPREFIX | align);
        SelectObject(dc, old);
        if (!height) throw std::runtime_error("Cannot draw the surface sheet label");
    }

    ~Canvas() {
        if (previous) SelectObject(dc, previous);
        if (bitmap) DeleteObject(bitmap);
        if (dc) DeleteDC(dc);
    }
};

struct ComApartment {
    HRESULT result = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    ComApartment() {
        if (result != RPC_E_CHANGED_MODE) check_hr(result, "Initialize COM for surface images");
    }
    ~ComApartment() { if (SUCCEEDED(result)) CoUninitialize(); }
};

// Long paths, native shader identifiers and vector components can exceed one
// text column. Measure using the destination font and wrap the original text.
constexpr LONG detail_padding=18, detail_lane_gap=16, detail_min_width=1664;
constexpr LONG detail_start_y=47, detail_line_height=20, detail_group_height=23;
enum class Ink { Heading, Label, Value };
struct InkRun { LONG x{}, y{}; Ink ink{}; std::wstring text; };
struct DetailLayout { std::vector<InkRun> runs; unsigned lanes=0; };

struct DetailFonts {
    Font heading{16,FW_SEMIBOLD};
    Font label{15,FW_NORMAL};
    Font value{16,FW_NORMAL};
    const Font& get(Ink ink) const {
        if (ink==Ink::Heading) return heading;
        return ink==Ink::Label ? label : value;
    }
};

size_t fit_run(HDC dc, const Font& font, std::wstring_view text, LONG available, bool fresh_line) {
    const auto old=SelectObject(dc,font.handle);
    SIZE size{};
    int fit{};
    const BOOL ok=GetTextExtentExPointW(dc,text.data(),static_cast<int>(text.size()),available,&fit,nullptr,&size);
    SelectObject(dc,old);
    if (!ok) throw std::runtime_error("Cannot measure the surface sheet diagnostics");
    if (static_cast<size_t>(fit)==text.size() || !fit) return static_cast<size_t>(fit);
    // Keep identifiers, path segments and numbers together when a break is available.
    const auto split=text.substr(0,fit).find_last_of(L" /\\,");
    if (split!=text.npos) return split+1;
    if (!fresh_line) return 0;
    if (IS_HIGH_SURROGATE(text[fit-1]) && IS_LOW_SURROGATE(text[fit])) --fit;
    return static_cast<size_t>(fit);
}

using DetailRow=std::vector<InkRun>;

std::vector<DetailRow> wrap_detail(const Canvas& canvas, const DetailFonts& fonts, LONG width,
                                    std::wstring_view label, std::wstring_view value, bool heading=false) {
    std::vector<DetailRow> wrapped(1);
    LONG x=0;
    auto newline=[&] { wrapped.emplace_back(); x=0; };
    auto append=[&](std::wstring_view text, Ink ink) {
        const auto& font=fonts.get(ink);
        while (!text.empty()) {
            const auto count=fit_run(canvas.dc,font,text,width-x,x==0);
            if (!count) {
                if (x==0) throw std::length_error("Surface sheet diagnostics cannot fit one text character");
                newline();
                continue;
            }
            const auto piece=text.substr(0,count);
            wrapped.back().push_back({x,0,ink,std::wstring(piece)});
            x+=canvas.text_width(piece,font);
            text.remove_prefix(count);
            if (!text.empty()) newline();
        }
    };
    append(label,heading ? Ink::Heading : Ink::Label);
    if (!value.empty()) {
        if (x>0) x=std::min(width,x+9);
        append(value,Ink::Value);
    }
    return wrapped;
}

DetailLayout layout_detail(const Canvas& canvas, const DetailFonts& fonts,
                           const std::vector<SheetDetailGroup>& groups, LONG height,
                           LONG lane_width, bool separate_groups) {
    DetailLayout layout;
    const LONG bottom=height-detail_padding;
    if (bottom<detail_start_y+detail_group_height+detail_line_height)
        throw std::length_error("Sheet cells are too short to show capture diagnostics");
    unsigned lane=0;
    LONG y=detail_start_y;
    auto next_lane=[&] { ++lane; y=detail_start_y; };
    auto place=[&](const DetailRow& row, LONG line_height) {
        const LONG left=detail_padding+static_cast<LONG>(lane)*(lane_width+detail_lane_gap);
        for (const auto& run : row)
            layout.runs.push_back({left+run.x,y,run.ink,run.text});
        y+=line_height;
    };
    for (const auto& group : groups) {
        const auto heading=wrap_detail(canvas,fonts,lane_width,group.title,{},true);
        const LONG heading_height=static_cast<LONG>(heading.size())*detail_group_height;
        LONG first_item_height=detail_line_height;
        if (!group.lines.empty()) {
            const auto& first=group.lines.front();
            const auto first_rows=wrap_detail(canvas,fonts,lane_width,first.label,first.value).size();
            first_item_height=std::min(bottom-detail_start_y-heading_height,
                                       static_cast<LONG>(first_rows)*detail_line_height);
        }
        if (y>detail_start_y && (separate_groups || y+heading_height+first_item_height>bottom))
            next_lane();
        auto place_heading=[&] { for (const auto& row : heading) place(row,detail_group_height); };
        place_heading();
        for (const auto& line : group.lines) {
            const auto wrapped=wrap_detail(canvas,fonts,lane_width,line.label,line.value);
            const auto item_height=static_cast<LONG>(wrapped.size())*detail_line_height;
            if (item_height<=bottom-detail_start_y-heading_height && y+item_height>bottom) {
                next_lane();
                place_heading();
            }
            for (const auto& row : wrapped) {
                if (y+detail_line_height>bottom) {
                    next_lane();
                    place_heading();
                }
                place(row,detail_line_height);
            }
        }
        y+=9;
    }
    layout.lanes=lane+1;
    return layout;
}

void fill(HDC dc, RECT box, COLORREF color) {
    SetDCBrushColor(dc,color);
    FillRect(dc,&box,static_cast<HBRUSH>(GetStockObject(DC_BRUSH)));
}

void draw_detail(const Canvas& canvas, RECT box, const DetailLayout& layout, const DetailFonts& fonts,
                 const Font& title_font, const std::wstring& title) {
    fill(canvas.dc,box,RGB(32,42,51));
    fill(canvas.dc,{box.left,box.top,box.right,box.top+36},RGB(42,56,67));
    auto draw=[&](LONG x,LONG y,const Font& font,COLORREF color,const std::wstring& text) {
        const auto old=SelectObject(canvas.dc,font.handle);
        SetTextColor(canvas.dc,color);
        const BOOL ok=TextOutW(canvas.dc,box.left+x,box.top+y,text.data(),static_cast<int>(text.size()));
        SelectObject(canvas.dc,old);
        if (!ok) throw std::runtime_error("Cannot draw the surface sheet diagnostics");
    };
    draw(detail_padding,5,title_font,RGB(245,248,250),title);
    for (const auto& run : layout.runs) {
        const auto color=run.ink==Ink::Heading ? RGB(130,207,219) :
                         run.ink==Ink::Label ? RGB(185,203,213) : RGB(248,249,250);
        draw(run.x,run.y,fonts.get(run.ink),color,run.text);
    }
}
}

struct SurfaceSheetImage::Impl {
    FrameReadback reader;
    ComApartment com;
    ComPtr<IWICImagingFactory> factory;
    unsigned frame_width, frame_height;
    unsigned width, height, sheet_width, sheet_height;
    struct ComparisonFrame {
        std::filesystem::path path;
        std::wstring time_label, angle_label;
        std::unique_ptr<std::uint32_t[]> pixels;
    };
    std::array<ComparisonFrame, render_rows * columns> frames;
    bool comparison, model_sheet;
    bool details_added{};
    Canvas canvas;
    Font time_font{20, FW_SEMIBOLD};
    Font angle_font{20, FW_NORMAL};
    std::bitset<rows * columns> captured;

    void finish_tile(unsigned row, unsigned col, std::wstring_view label, std::wstring_view detail) {
        const LONG left = margin + col * (width + gutter);
        const LONG right = left + width;
        const LONG top = header + row * (height + caption + gutter) + height;
        const LONG bottom = top + caption;
        const RECT band{left, top, right, bottom};
        SetDCBrushColor(canvas.dc, RGB(40, 46, 52));
        FillRect(canvas.dc, &band, static_cast<HBRUSH>(GetStockObject(DC_BRUSH)));
        const LONG split = left + (right - left) / (row == 0 ? 3 : 2);
        canvas.label(label, {left + 12, top, split, bottom}, time_font, RGB(241, 243, 245), DT_LEFT);
        canvas.label(detail, {split, top, right - 12, bottom}, angle_font, RGB(203, 211, 218), DT_RIGHT);
        GdiFlush();
        captured.set(row * columns + col);
    }

    void save_comparison_frame(unsigned i) {
        auto& frame = frames[i];
        auto bitmap = bitmap_from_pixels(factory.Get(), frame.pixels.get(), frame_width, frame_height);
        const unsigned row = 1 + i / columns, col = i % columns;
        const unsigned x = margin + col * (width + gutter);
        const unsigned y = header + row * (height + caption + gutter);
        auto* destination = canvas.pixels + size_t(y) * sheet_width + x;
        // Fill the 4:3 sheet tile from the middle of the 16:10 capture while
        // preserving the road's proportions. Keep the full frame in the PNG.
        const double scale = std::max(double(width) / frame_width, double(height) / frame_height);
        const UINT scaled_width = static_cast<UINT>(std::lround(frame_width * scale));
        const UINT scaled_height = static_cast<UINT>(std::lround(frame_height * scale));
        ComPtr<IWICBitmapScaler> scaler;
        check_hr(factory->CreateBitmapScaler(&scaler), "Create comparison image scaler");
        check_hr(scaler->Initialize(bitmap.Get(), scaled_width, scaled_height, WICBitmapInterpolationModeFant),
                 "Scale comparison image");
        ComPtr<IWICBitmapSource> scaled;
        check_hr(WICConvertBitmapSource(GUID_WICPixelFormat32bppBGR, scaler.Get(), &scaled),
                 "Convert comparison tile pixels");
        const WICRect crop{static_cast<INT>((scaled_width - width) / 2),
                           static_cast<INT>((scaled_height - height) / 2),
                           static_cast<INT>(width), static_cast<INT>(height)};
        const UINT stride = sheet_width * 4;
        check_hr(scaled->CopyPixels(&crop, stride, height * stride,
                                    reinterpret_cast<BYTE*>(destination)), "Copy comparison tile pixels");
        finish_tile(row, col, frame.time_label, frame.angle_label);
        save_capture_png(factory.Get(), bitmap.Get(), frame.path);
    }

    Impl(unsigned capture_width, unsigned capture_height, ID3D11Resource* resource, std::wstring_view heading,
         const std::array<std::wstring, 4>& settings, bool comparison_mode, bool model_mode)
        : reader(capture_width, capture_height, resource), frame_width(capture_width), frame_height(capture_height),
          width(comparison_mode ? 640 : capture_width), height(comparison_mode ? 480 : capture_height),
          sheet_width(2 * margin + columns * width + (columns - 1) * gutter),
          sheet_height(header + rows * (height + caption) + (rows - 1) * gutter + margin),
          comparison(comparison_mode), model_sheet(model_mode) {
        if (comparison && model_sheet) throw std::invalid_argument("Only road sheets support named comparisons");
        if (heading.empty()) throw std::invalid_argument("The surface sheet requires a title");
        factory = create_capture_imaging_factory();
        canvas.create(sheet_width, sheet_height);
        std::fill_n(canvas.pixels, size_t(sheet_width) * header, 0xff000000u);
        const COLORREF white = RGB(255, 255, 255);
        const Font title(30, FW_SEMIBOLD);
        canvas.label(heading, {margin, 2, static_cast<LONG>(sheet_width - margin), 38}, title, white, DT_LEFT);

        constexpr std::array labels{L"Diffuse RGBA", L"Specular RGBA", L"Ambient RGBA", L"Specular power"};
        const Font setting_name(20, FW_SEMIBOLD);
        const Font setting_value(22, FW_NORMAL);
        const LONG unit = (sheet_width - 2 * margin) / 7;
        for (unsigned i = 0; i < labels.size(); ++i) {
            const LONG left = margin + 2 * i * unit;
            const LONG right = i + 1 == labels.size() ? sheet_width - margin : left + 2 * unit - gutter;
            const LONG value_left = left + canvas.text_width(labels[i], setting_name) + 12;
            canvas.label(labels[i], {left, 38, value_left - 8, header - 3}, setting_name, white, DT_LEFT);
            const std::wstring_view value = settings[i].empty() ? std::wstring_view(L"Not set") : settings[i];
            const RECT value_box{value_left, 38, right, header - 3};
            const LONG measured = canvas.text_width(value, setting_value);
            if (measured > right - value_left) {
                const Font smaller(std::max(1L, 22 * (right - value_left - 1) / measured), FW_NORMAL);
                canvas.label(value, value_box, smaller, white, DT_LEFT);
            } else {
                canvas.label(value, value_box, setting_value, white, DT_LEFT);
            }
        }
        GdiFlush();
    }
};

SurfaceSheetImage::SurfaceSheetImage(unsigned width, unsigned height, ID3D11Resource* resource,
                                     std::wstring_view title, const std::array<std::wstring, 4>& material_settings,
                                     bool comparison, bool model_sheet)
    : impl_(std::make_unique<Impl>(width, height, resource, title, material_settings, comparison, model_sheet)) {}
SurfaceSheetImage::~SurfaceSheetImage() = default;
float SurfaceSheetImage::frame_aspect() const noexcept {
    return static_cast<float>(impl_->frame_width) / impl_->frame_height;
}

void SurfaceSheetImage::add_render(unsigned render_row, unsigned col, std::wstring_view time_label,
                                   std::wstring_view angle_label, const std::filesystem::path& screenshot) {
    auto& s = *impl_;
    if (render_row >= render_rows || col >= columns ||
        (s.model_sheet && render_row==render_rows-1 && col==columns-1))
        throw std::out_of_range("Invalid surface sheet tile");
    const unsigned row = 1 + render_row;
    const auto index = row * columns + col;
    if (s.captured[index]) throw std::logic_error("Surface sheet tile already captured");
    if (s.comparison) {
        if (screenshot.empty()) throw std::logic_error("The comparison shot needs an output path");
        auto& frame = s.frames[render_row * columns + col];
        frame.path = screenshot;
        frame.time_label = time_label;
        frame.angle_label = angle_label;
        frame.pixels = std::make_unique_for_overwrite<std::uint32_t[]>(size_t(s.frame_width) * s.frame_height);
        s.reader.map(true).copy_bgra(frame.pixels.get(), s.frame_width);
        s.captured.set(index);
    } else {
        if (!screenshot.empty()) throw std::logic_error("Individual shots require a comparison sheet");
        const unsigned x = margin + col * (s.width + gutter);
        const unsigned y = header + row * (s.height + caption + gutter);
        auto* destination = s.canvas.pixels + size_t(y) * s.sheet_width + x;
        s.reader.map(true).copy_bgra(destination, s.sheet_width);
        s.finish_tile(row, col, time_label, angle_label);
    }
}

void SurfaceSheetImage::add_source_maps(const std::array<std::filesystem::path, 3>& paths,
                                       const std::array<ID3D11Texture2D*, 3>& textures) {
    auto& s = *impl_;
    constexpr std::array labels{L"Diffuse  ·  Slot 0", L"Specular  ·  Slot 1", L"Normal  ·  Slot 2"};
    for (unsigned col = 0; col < columns; ++col) {
        if (s.captured[col]) throw std::logic_error("Surface map already captured");
        if (!textures[col]) {
            s.finish_tile(0, col, labels[col], L"Unassigned");
            continue;
        }
        D3D11_TEXTURE2D_DESC desc{};
        textures[col]->GetDesc(&desc);
        const double scale = std::min(double(s.width) / desc.Width, double(s.height) / desc.Height);
        const auto width = static_cast<unsigned>(std::max(1L, std::lround(desc.Width * scale)));
        const auto height = static_cast<unsigned>(std::max(1L, std::lround(desc.Height * scale)));
        const auto pixels = read_sheet_texture(textures[col], width, height);
        const unsigned x = margin + col * (s.width + gutter) + (s.width - width) / 2;
        const unsigned y = header + (s.height - height) / 2;
        for (unsigned line = 0; line < height; ++line)
            std::copy_n(pixels.data() + size_t(line) * width, width,
                        s.canvas.pixels + size_t(y + line) * s.sheet_width + x);
        s.finish_tile(0, col, labels[col], paths[col].filename().wstring());
    }
}

void SurfaceSheetImage::add_details(const updater::Json& material, const updater::Json& frames) {
    auto& s=*impl_;
    if (s.details_added) throw std::logic_error("Surface sheet diagnostics already drawn");
    const DetailFonts fonts;
    const Font title_font(21,FW_SEMIBOLD);
    const LONG cell_height=static_cast<LONG>(s.height+caption);
    if (s.model_sheet) {
        const auto details=model_sheet_details(material,frames);
        constexpr LONG material_y=header;
        constexpr LONG row_gap=gutter;
        const LONG row_step=cell_height+row_gap;
        const LONG paired_height=2*cell_height+row_gap;
        // Put every camera's HDR sample beside the last two renders, including
        // the Night side sample. The right-hand panels use a named sample per phase.
        const LONG spare_x=static_cast<LONG>(margin+2*(s.width+gutter));
        const LONG spare_y=material_y+4*row_step;
        const LONG spare_width=static_cast<LONG>(s.width);
        const auto luminance=layout_detail(s.canvas,fonts,details.luminance,
            cell_height,spare_width-2*detail_padding,false);
        if (luminance.lanes!=1) throw std::length_error("Model sheet luminance must fit the last tile");
        draw_detail(s.canvas,{spare_x,spare_y,spare_x+spare_width,spare_y+cell_height},
            luminance,fonts,title_font,L"Luminance (measured / adapted)");

        constexpr LONG lane_width=300;
        const auto binding=layout_detail(s.canvas,fonts,details.material,cell_height,lane_width,false);
        const auto daylight=layout_detail(s.canvas,fonts,details.lighting[0],paired_height,lane_width,false);
        const auto nightlight=layout_detail(s.canvas,fonts,details.lighting[1],paired_height,lane_width,false);
        const LONG lanes=static_cast<LONG>(std::max({binding.lanes,daylight.lanes,nightlight.lanes}));
        const LONG panel_width=2*detail_padding+lanes*(lane_width+detail_lane_gap)-detail_lane_gap;
        const unsigned old_width=s.sheet_width;
        const LONG left=static_cast<LONG>(old_width-margin+gutter);
        const auto new_width=static_cast<unsigned>(left+panel_width+margin);
        s.canvas.extend_width(old_width,new_width,s.sheet_height);
        s.sheet_width=new_width;
        fill(s.canvas.dc,{static_cast<LONG>(old_width),0,static_cast<LONG>(new_width),header},RGB(0,0,0));
        const LONG day_y=material_y+row_step;
        const LONG night_y=material_y+3*row_step;
        draw_detail(s.canvas,{left,material_y,left+panel_width,material_y+cell_height},
            binding,fonts,title_font,L"Bound material");
        draw_detail(s.canvas,{left,day_y,left+panel_width,day_y+paired_height},
            daylight,fonts,title_font,details.lighting_titles[0]);
        draw_detail(s.canvas,{left,night_y,left+panel_width,night_y+paired_height},
            nightlight,fonts,title_font,details.lighting_titles[1]);
        GdiFlush();
        s.details_added=true;
        return;
    }
    const auto panels=sheet_detail_panels(material,frames);
    std::array<DetailLayout,rows> layouts;
    LONG panel_width=detail_min_width;
    // Try four comfortable text columns, then five narrower ones in the same
    // space. Unusually large materials/presets expand the diagnostics area.
    for (const unsigned target_lanes : {4u,5u}) {
        const LONG lane_width=(detail_min_width-2*detail_padding-(target_lanes-1)*detail_lane_gap)/target_lanes;
        unsigned used_lanes=0;
        for (unsigned row=0;row<rows;++row) {
            const bool separate=row==0 && panels[row].size()<=target_lanes;
            layouts[row]=layout_detail(s.canvas,fonts,panels[row],cell_height,lane_width,separate);
            if (separate && layouts[row].lanes>target_lanes)
                layouts[row]=layout_detail(s.canvas,fonts,panels[row],cell_height,lane_width,false);
            used_lanes=std::max(used_lanes,layouts[row].lanes);
        }
        if (used_lanes<=target_lanes) break;
        panel_width=2*detail_padding+static_cast<LONG>(used_lanes)*(lane_width+detail_lane_gap)-detail_lane_gap;
        if (target_lanes==4) panel_width=detail_min_width;
    }
    const unsigned old_width=s.sheet_width;
    const LONG left=static_cast<LONG>(old_width-margin+gutter);
    const unsigned new_width=static_cast<unsigned>(left+panel_width+margin);
    s.canvas.extend_width(old_width,new_width,s.sheet_height);
    s.sheet_width=new_width;
    fill(s.canvas.dc,{static_cast<LONG>(old_width),0,static_cast<LONG>(new_width),header},RGB(0,0,0));
    for (unsigned row=0;row<rows;++row) {
        const LONG top=header+row*(cell_height+gutter);
        const RECT box{left,top,left+panel_width,top+cell_height};
        const auto title=row==0 ? std::wstring(L"Bound material") :
            std::wstring(surface_sheet_phases[row-1].label)+L" lighting";
        draw_detail(s.canvas,box,layouts[row],fonts,title_font,title);
    }
    GdiFlush();
    s.details_added=true;
}

void SurfaceSheetImage::save(const std::filesystem::path& output) {
    auto& s = *impl_;
    const size_t expected_tiles=rows*columns-(s.model_sheet?1:0);
    if (s.captured.count()!=expected_tiles)
        throw std::logic_error("All surface sheet views must be captured before saving");
    if (!s.details_added) throw std::logic_error("Surface sheet capture diagnostics are missing");
    // Finish all native renders before CPU scaling or PNG compression can affect
    // the elapsed time used by HDR adaptation at the following camera pose.
    for (unsigned i = 0; i < s.frames.size(); ++i) {
        if (s.frames[i].pixels) {
            s.save_comparison_frame(i);
            s.frames[i].pixels.reset();
        }
    }
    auto bitmap = bitmap_from_pixels(s.factory.Get(), s.canvas.pixels, s.sheet_width, s.sheet_height);
    save_capture_png(s.factory.Get(), bitmap.Get(), output);
}
}
