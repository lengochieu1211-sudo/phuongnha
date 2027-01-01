namespace SysPulseMonitor.UI;

/// <summary>Shared native Connect dialog chrome; no session or network behavior.</summary>
internal static class ConnectDialogLayout
{
    internal static TableLayoutPanel Root(int sections)
    {
        var root=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1,
            RowCount=sections+2, Padding=new Padding(14), Tag="window", Margin=Padding.Empty };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
        for(int i=0;i<sections;i++) root.RowStyles.Add(new RowStyle(SizeType.Percent,100f/sections));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,56));
        return root;
    }

    internal static Label Header(string text)=>new()
    {
        Text=text, Dock=DockStyle.Fill, Font=new Font("Segoe UI",12f,FontStyle.Bold),
        TextAlign=ContentAlignment.MiddleLeft, Margin=new Padding(0,0,0,8), Tag="primary"
    };

    internal static Button Action(string text,bool primary)
    {
        var button=new Button { Text=text,Dock=DockStyle.Fill, AutoSize=false,
            Margin=new Padding(0,3,0,3), TextAlign=ContentAlignment.MiddleCenter };
        if(primary) ThemePalette.StylePrimaryButton(button); else ThemePalette.StyleNeutralButton(button);
        return button;
    }

    internal static TableLayoutPanel Section(string heading,string text,params Button[] actions)
    {
        var card=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=3,
            Padding=new Padding(12,8,12,8), Margin=new Padding(0,0,0,8), Tag="card" };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute,27));
        card.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
        card.Controls.Add(new Label { Text=heading,Dock=DockStyle.Fill,Tag="primary",
            Font=new Font("Segoe UI",10f,FontStyle.Bold),Margin=Padding.Empty,TextAlign=ContentAlignment.MiddleLeft },0,0);
        card.Controls.Add(new Label { Text=text,Dock=DockStyle.Fill,Tag="secondary",
            Margin=new Padding(0,3,0,3),TextAlign=ContentAlignment.MiddleLeft },0,1);
        var row=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=actions.Length,RowCount=1,
            Tag="card",Margin=Padding.Empty };
        row.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        for(int i=0;i<actions.Length;i++)
        {
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/actions.Length));
            actions[i].Margin=new Padding(0,3,i==actions.Length-1?0:8,3);
            row.Controls.Add(actions[i],i,0);
        }
        card.Controls.Add(row,0,2);
        return card;
    }

    internal static Panel Footer(Label status)
    {
        var panel=new Panel { Dock=DockStyle.Fill,Padding=new Padding(10,5,10,5),
            Tag="statusbar", Margin=Padding.Empty };
        status.Tag="secondary";
        status.Margin=Padding.Empty;
        panel.Controls.Add(status);
        return panel;
    }
}
