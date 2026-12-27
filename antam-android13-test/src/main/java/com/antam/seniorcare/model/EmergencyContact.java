package com.antam.seniorcare.model;

public class EmergencyContact {
    public long id;
    public String name;
    public String relation;     // Con trai, Con gái, Bác sĩ, Hàng xóm...
    public String phone;
    public String email;
    public boolean isPrimary;   // Primary contact receives automatic phone call

    public EmergencyContact() {}

    public EmergencyContact(long id, String name, String relation, String phone, String email, boolean isPrimary) {
        this.id = id;
        this.name = name;
        this.relation = relation;
        this.phone = phone;
        this.email = email;
        this.isPrimary = isPrimary;
    }
}
