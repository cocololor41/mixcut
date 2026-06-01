namespace Mixcut.AI.Vision;

public static class CocoLabels
{
    public static readonly string[] Classes =
    {
        "person", "bicycle", "car", "motorcycle", "airplane", "bus", "train", "truck", "boat", "traffic light",
        "fire hydrant", "stop sign", "parking meter", "bench", "bird", "cat", "dog", "horse", "sheep", "cow",
        "elephant", "bear", "zebra", "giraffe", "backpack", "umbrella", "handbag", "tie", "suitcase", "frisbee",
        "skis", "snowboard", "sports ball", "kite", "baseball bat", "baseball glove", "skateboard", "surfboard",
        "tennis racket", "bottle", "wine glass", "cup", "fork", "knife", "spoon", "bowl", "banana", "apple",
        "sandwich", "orange", "broccoli", "carrot", "hot dog", "pizza", "donut", "cake", "chair", "couch",
        "potted plant", "bed", "dining table", "toilet", "tv", "laptop", "mouse", "remote", "keyboard",
        "cell phone", "microwave", "oven", "toaster", "sink", "refrigerator", "book", "clock", "vase",
        "scissors", "teddy bear", "hair drier", "toothbrush"
    };

    private static readonly Dictionary<string, string> ChineseLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["person"] = "人物",
        ["bicycle"] = "自行车",
        ["car"] = "车辆",
        ["motorcycle"] = "摩托车",
        ["airplane"] = "飞机",
        ["bus"] = "公交车",
        ["train"] = "火车",
        ["truck"] = "卡车",
        ["boat"] = "船",
        ["traffic light"] = "红绿灯",
        ["cat"] = "猫",
        ["dog"] = "狗",
        ["horse"] = "马",
        ["backpack"] = "背包",
        ["handbag"] = "手提包",
        ["bottle"] = "瓶子",
        ["cup"] = "杯子",
        ["bowl"] = "碗",
        ["chair"] = "椅子",
        ["couch"] = "沙发",
        ["bed"] = "床",
        ["dining table"] = "餐桌",
        ["tv"] = "电视",
        ["laptop"] = "笔记本电脑",
        ["mouse"] = "鼠标",
        ["keyboard"] = "键盘",
        ["cell phone"] = "手机",
        ["book"] = "书",
        ["clock"] = "时钟",
        ["vase"] = "花瓶"
    };

    public static string Lookup(string className)
    {
        return ChineseLabels.TryGetValue(className, out var chinese) ? chinese : className;
    }

    public static string Lookup(int classIndex)
    {
        if (classIndex < 0 || classIndex >= Classes.Length)
            return classIndex.ToString();

        return Lookup(Classes[classIndex]);
    }
}
