from PIL import Image, ImageDraw

def make(size):
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    s = size / 64.0
    def R(box, fill, outline=None):
        d.rectangle(tuple(int(v * s) for v in box), fill=fill, outline=outline)
    # body
    R((8, 22, 56, 46), (45, 62, 84, 255))
    R((12, 26, 52, 42), (232, 238, 245, 255))
    # scanner lid / glass
    R((14, 8, 50, 20), (70, 130, 200, 255))
    R((18, 11, 46, 18), (180, 215, 250, 255))
    # paper out
    R((20, 44, 44, 58), (255, 255, 255, 255), (90, 105, 125, 255))
    # indicator
    R((46, 29, 50, 33), (80, 220, 120, 255))
    return img

sizes = [16, 32, 48, 64, 128, 256]
imgs = [make(sz) for sz in sizes]
imgs[0].save("app.ico", format="ICO", sizes=[(sz, sz) for sz in sizes], append_images=imgs[1:])
print("app.ico created")
